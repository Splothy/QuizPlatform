using Infrastructure.Persistence;
using Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;
using Xunit;
using Npgsql;

namespace Api.Tests.Integration;

public sealed class OwnerMigrationTests
{
    [Fact]
    public async Task LegacyQuizzesBecomeOwnerDraftsOnlyOnce()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:18.3").Build();
        await postgres.StartAsync();
        await using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(postgres.GetConnectionString()).UseSnakeCaseNamingConvention().Options);
        await db.GetService<IMigrator>().MigrateAsync("20261217115400_AddQuizQuestions");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO quizzes (id, title, description, created_at, settings)
            VALUES ('00000000-0000-0000-0000-000000000001', 'Legacy', 'Demo', NOW(), jsonb_build_object());
            INSERT INTO categories (id, name, created_at)
            VALUES ('00000000-0000-0000-0000-000000000002', 'Demo', NOW());
            INSERT INTO quiz_categories (quiz_id, category_id)
            SELECT quizzes.id, categories.id FROM quizzes CROSS JOIN categories;
            """);

        await db.Database.MigrateAsync();
        var quiz = await db.Quizzes.Select(q => new { q.Id, q.OwnerId, q.IsDraft }).SingleAsync();
        Assert.Equal(Guid.Parse("00000000-0000-0000-0000-000000000001"), quiz.Id.Value);
        Assert.True(quiz.IsDraft);
        Assert.Equal(AccountsConfiguration.OwnerId, quiz.OwnerId);
        Assert.Equal(quiz.OwnerId, (await db.UserRoles.SingleAsync()).UserId);
        Assert.False((await db.Users.SingleAsync()).EmailConfirmed);
        Assert.Equal(1, await db.QuizCategories.CountAsync());
        await db.Quizzes.ExecuteUpdateAsync(set => set.SetProperty(q => q.IsDraft, false));
        await db.Database.MigrateAsync();
        Assert.False(await db.Quizzes.Select(q => q.IsDraft).SingleAsync());
    }

    [Fact]
    public async Task LegacyDatabaseCopyPreservesAllQuizDataWhenOverQuotaAndCanRollBackBeforeCutover()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:18.3").WithDatabase("legacy").Build();
        await postgres.StartAsync();
        const string legacy = "20261217115400_AddQuizQuestions";
        static ApplicationDbContext Connect(string connection)
            => new(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(connection)
                .UseSnakeCaseNamingConvention().Options);

        var source = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString()) { Pooling = false };
        await using (var original = Connect(source.ConnectionString))
        {
            await original.GetService<IMigrator>().MigrateAsync(legacy);
            await original.Database.ExecuteSqlRawAsync("""
                INSERT INTO categories VALUES (gen_random_uuid(), 'Географія', now());
                INSERT INTO quizzes (id, title, description, created_at, settings)
                SELECT gen_random_uuid(), 'Demo ' || i, 'Text', now(),
                    jsonb_build_object('TimeLimitSeconds',20,'ShuffleQuestions',true)
                FROM generate_series(1,8) i;
                INSERT INTO quiz_categories SELECT q.id, c.id FROM quizzes q CROSS JOIN categories c;
                INSERT INTO questions (id, quiz_id, text, position)
                SELECT gen_random_uuid(), id, 'Q' || i, i FROM quizzes CROSS JOIN generate_series(0,2) i
                WHERE title <> 'Demo 8';
                INSERT INTO answers (id, question_id, text, position, is_correct)
                SELECT gen_random_uuid(), id, 'A' || i, i, i = 1 FROM questions CROSS JOIN generate_series(0,3) i;
                INSERT INTO quiz_images (id, quiz_id, original_name) SELECT gen_random_uuid(), id, 'test.jpg' FROM quizzes;
                """);
        }
        await using (var control = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(source.ConnectionString)
            { Database = "postgres" }.ConnectionString))
        {
            await control.OpenAsync();
            await using var command = new NpgsqlCommand("CREATE DATABASE migration_copy TEMPLATE legacy", control);
            await command.ExecuteNonQueryAsync();
        }
        source.Database = "migration_copy";
        await using var copy = Connect(source.ConnectionString);
        const string snapshot = """
            SELECT jsonb_build_array(
                (SELECT jsonb_agg(to_jsonb(q) - 'owner_id' - 'is_draft' - 'deleted_at' - 'deleted_with_owner'
                  - 'is_blocked' - 'is_hidden' - 'review_requested_at' ORDER BY id) FROM quizzes q),
                (SELECT jsonb_agg(to_jsonb(c) ORDER BY id) FROM categories c WHERE name = 'Географія'),
                (SELECT jsonb_agg(to_jsonb(l) ORDER BY quiz_id, category_id) FROM quiz_categories l),
                (SELECT jsonb_agg(to_jsonb(p) ORDER BY id) FROM questions p),
                (SELECT jsonb_agg(to_jsonb(a) ORDER BY id) FROM answers a),
                (SELECT jsonb_agg(to_jsonb(i) - 'size_bytes' ORDER BY id) FROM quiz_images i)
            )::text AS "Value"
            """;
        var before = await copy.Database.SqlQueryRaw<string>(snapshot).SingleAsync();
        await copy.Database.MigrateAsync();
        Assert.Equal(8, await copy.Quizzes.CountAsync(q => q.IsDraft && q.OwnerId == AccountsConfiguration.OwnerId));
        Assert.Equal(1, await copy.Categories.CountAsync(c => c.Name == "Географія"));
        Assert.Equal(before, await copy.Database.SqlQueryRaw<string>(snapshot).SingleAsync());
        await copy.GetService<IMigrator>().MigrateAsync(legacy);
        Assert.Equal(before, await copy.Database.SqlQueryRaw<string>(snapshot).SingleAsync());
        await copy.Database.MigrateAsync();
        Assert.Equal(before, await copy.Database.SqlQueryRaw<string>(snapshot).SingleAsync());
    }
}
