using System.Diagnostics;
using System.Text.Json;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tests.Common;
using Xunit;
using Xunit.Abstractions;

namespace Api.Tests.Integration;

public sealed class CatalogLoadTests(IntegrationTestWebFactory factory, ITestOutputHelper output) : PlayApiTest(factory)
{
    private static bool Audit => Environment.GetEnvironmentVariable("QUIZ_CATALOG_AUDIT") == "1";

    // Only replay read-only requests against this fixture's isolated PostgreSQL container.
    private async Task Explain(HttpClient client, string path, string name)
    {
        if (!Audit) return;
        var commands = new List<NpgsqlCommand>();
        using (var observer = new LiveLoadTests.Commands(Factory.Services.GetRequiredService<IHttpContextAccessor>())
        {
            Capture = command =>
            {
                var sql = command.CommandText.TrimStart();
                if ((sql.StartsWith("SELECT") || sql.StartsWith("WITH")) &&
                    (sql.Contains("quiz_versions") || sql.Contains("participants") || sql.Contains("attempts")))
                    commands.Add(((NpgsqlCommand)command).Clone());
            }
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-Explain", "1");
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
        }
        Assert.NotEmpty(commands);
        await using var connection = new NpgsqlConnection(Factory.TestConnectionString());
        await connection.OpenAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, tx))
            await readOnly.ExecuteNonQueryAsync();
        foreach (var query in commands)
        {
            await using var plan = query;
            plan.Transaction = null;
            plan.Connection = connection;
            plan.Transaction = tx;
            plan.CommandText = "EXPLAIN (ANALYZE, BUFFERS, TIMING OFF) " + plan.CommandText;
            output.WriteLine($"PLAN {name}");
            await using var reader = await plan.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var line = reader.GetString(0).Trim();
                if (line.Contains("actual rows=") || line.Contains("Sort Method") || line.Contains("Batches:") ||
                    line.Contains("temp read=") || line.StartsWith("Execution Time"))
                    output.WriteLine(line);
            }
        }
    }

    internal static async Task SeedCatalog(ApplicationDbContext db, Guid quizId, Guid versionId)
    {
        // Copy the shape of a real publication. The private template must never appear in search.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO quizzes (id, title, description, created_at, settings, owner_id,
                is_draft, deleted_with_owner, is_blocked, is_hidden)
            SELECT gen_random_uuid(), 'CatalogFixture ' || i, q.description, now(), q.settings, q.owner_id,
                false, false, false, false
            FROM quizzes q CROSS JOIN generate_series(1,10000) i WHERE q.id = {quizId};

            INSERT INTO quiz_versions (id, quiz_id, variant, revision, published_at, visibility, allow_copy,
                category_ids, title, description, question_count, max_points, duration_seconds, payload, retained)
            SELECT gen_random_uuid(), q.id, 1, 1, now(), 'public', true, v.category_ids, q.title,
                q.description, v.question_count, v.max_points, v.duration_seconds, v.payload, false
            FROM quizzes q CROSS JOIN quiz_versions v WHERE v.id = {versionId} AND q.title LIKE 'CatalogFixture %';

            INSERT INTO quiz_workspaces (quiz_id, revision, question_count, published_id, needs_moderation)
            SELECT quiz_id, 1, question_count, id, false FROM quiz_versions WHERE visibility = 'public';

            INSERT INTO participants (id, quiz_id, scope, variant, player_id, guest, name, private_name,
                started, extra, completed, total_points, maximum, graded, last_completion,
                points, correct, duration_ticks, best_at, finish_order)
            SELECT gen_random_uuid(), quiz_id, quiz_id, 1, gen_random_uuid(), true, 'Player', 'Player',
                1, 0, 1, 0, max_points, 1, now() - i * interval '1 day' + interval '1 hour',
                0, 0, 10000, now(), i
            FROM quiz_versions CROSS JOIN generate_series(1,10) i WHERE visibility = 'public';

            ANALYZE quizzes;
            ANALYZE quiz_versions;
            ANALYZE quiz_workspaces;
            ANALYZE participants;
            """);
    }

    [Fact, Trait("Category", "Load")]
    public async Task CatalogPagesRankTenThousandPublicationsWithOneHundredThousandParticipantRecords()
    {
        using var author = await Member();
        var doc = await Document();
        var template = await Create(author, doc);
        var version = await Publish(author, template, "private");
        await SeedCatalog(DbContext, template.Id, version.VersionId);
        using var guest = Guest();
        var categories = doc.CategoryIds!;
        async Task Measure(string name, string path, int total)
        {
            var samples = new List<double>();
            for (var i = 0; i <= 20; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var page = await Read<JsonElement>(await guest.GetAsync(path));
                if (i > 0) samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Assert.Equal(total, page.GetProperty("total").GetInt32());
                var items = page.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(25, items.Select(x => x.GetProperty("id").GetGuid()).Distinct().Count());
                Assert.All(items, x => Assert.Equal(7, x.GetProperty("popularity").GetInt32()));
            }
            output.WriteLine($"Catalog {name}: p50 {samples.Order().ElementAt(9):F1} ms, p95 {samples.Order().ElementAt(18):F1} ms");
            await Explain(guest, path, name);
        }
        await Measure("popular", Root, 10000);
        await Measure("search", $"{Root}?search=catalogfixture%2012&categoryId={categories[0]}&categoryId={categories[1]}&maxMinutes=1&page=2", 111);
        var broad = await Get(guest, $"{Root}?search=catalogfixture&page=400");
        Assert.Equal(10000, broad.GetProperty("total").GetInt32());
        Assert.Equal(25, broad.GetProperty("items").GetArrayLength());
        var empty = await Get(guest, $"{Root}?search=catalogfixture%2012&page=6");
        Assert.Equal(111, empty.GetProperty("total").GetInt32());
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        if (Audit) await LargeReports();
    }

    internal static async Task SeedReports(ApplicationDbContext db, Guid quizId, int size)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            WITH rows AS (
                INSERT INTO participants
                SELECT (jsonb_populate_record(p, jsonb_build_object('id', gen_random_uuid(),
                    'player_id', gen_random_uuid(), 'last_completion', now() - i * interval '1 second'))).*
                FROM participants p CROSS JOIN generate_series(1, {size - 1}) i WHERE p.scope = {quizId}
                RETURNING id, player_id
            )
            INSERT INTO attempts
            SELECT (jsonb_populate_record(a, jsonb_build_object('id', gen_random_uuid(),
                'participant_id', r.id, 'player_id', r.player_id, 'request_id', gen_random_uuid()))).*
            FROM attempts a CROSS JOIN rows r WHERE a.scope = {quizId};
            ANALYZE participants;
            ANALYZE attempts;
            """);
    }

    private async Task LargeReports()
    {
        using var owner = await Member();
        using var guest = await Visitor();
        var doc = await Document(10);
        var quiz = await Create(owner, doc);
        var version = await Publish(owner, quiz);
        var attempt = AttemptPath(await Start(guest, quiz.Id));
        foreach (var q in doc.Questions!) await Post(guest, attempt + "/answers", Pick(q));
        const int size = 10_000;
        await SeedReports(DbContext, quiz.Id, size);
        async Task Probe(string name, string path, Action<JsonElement> check)
        {
            var samples = new List<double>();
            for (var i = 0; i <= 20; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var result = await Get(owner, path);
                if (i > 0) samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                check(result);
            }
            LiveLoadTests.Stats(output, name, samples);
            await Explain(owner, path, name);
        }
        await Probe("owner", $"{Root}/{quiz.Id}/statistics?page=2", result =>
        {
            Assert.Equal(size, result.GetProperty("participants").GetProperty("total").GetInt32());
            Assert.Equal(size, result.GetProperty("variants")[0].GetProperty("completions").GetInt32());
            Assert.Equal(25, result.GetProperty("history").GetArrayLength());
        });
        await Probe("distribution", $"/api/runs/{version.VersionId}/statistics", result =>
        {
            Assert.Equal(10, result.GetProperty("questions").GetArrayLength());
            Assert.Equal(10, result.GetProperty("choices").GetArrayLength());
            Assert.All(result.GetProperty("questions").EnumerateArray(), q => Assert.Equal(size, q.GetProperty("correct").GetInt32()));
            Assert.All(result.GetProperty("choices").EnumerateArray(), c => Assert.Equal(size, c.GetProperty("votes").GetInt32()));
        });
    }
}
