using System.Net.Http.Json;
using System.Text.Json;
using Api.Controllers;
using Microsoft.AspNetCore.Mvc;
using Tests.Common;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class ApiContractTests(IntegrationTestWebFactory factory) : QuizApiTest(factory)
{
    [Fact]
    public void ControllersDoNotDependOnInfrastructureTypes()
    {
        var controllers = typeof(EditorController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract);
        foreach (var controller in controllers)
        {
            var parameters = controller.GetConstructors().SelectMany(c => c.GetParameters())
                .Concat(controller.GetMethods().SelectMany(m => m.GetParameters()));
            Assert.DoesNotContain(parameters, p => p.ParameterType.Namespace?.StartsWith("Infrastructure.") == true);
        }
    }

    [Fact]
    public async Task DocumentedOperationsAndSuccessCodesMatchOpenApi()
    {
        var lines = await File.ReadAllLinesAsync(Path.Combine(AppContext.BaseDirectory, "API.md"));
        var documented = lines.Where(l => l.StartsWith("| `"))
            .Select(l => l.Split('|'))
            .ToDictionary(parts => parts[1].Trim().Trim('`'), parts => parts[3].Trim());
        var spec = await Read<JsonElement>(await Client.GetAsync("/openapi/v1.json"));
        var actual = new Dictionary<string, string>();
        foreach (var path in spec.GetProperty("paths").EnumerateObject())
        {
            // This service endpoint is not a controller and is documented separately.
            if (path.Name == "/api/internal/cleanup") continue;
            foreach (var method in path.Value.EnumerateObject())
            {
                if (!method.Value.TryGetProperty("responses", out var responses)) continue;
                var success = responses.EnumerateObject().Select(r => r.Name)
                    .Where(code => code.StartsWith('2') || code is "302" or "304").Order();
                actual.Add(method.Name.ToUpperInvariant() + " " + path.Name, string.Join(", ", success));
            }
        }
        Assert.NotEmpty(actual);
        Assert.Equal(documented.Keys.Order(), actual.Keys.Order());
        foreach (var (route, status) in documented)
            Assert.True(actual[route] == status, $"{route}: expected {status}, OpenAPI returned {actual[route]}");
    }

    [Fact]
    public async Task OpenApiIncludesBrowserHeadersOnlyWhereRequired()
    {
        var spec = await Read<JsonElement>(await Client.GetAsync("/openapi/v1.json"));
        var paths = spec.GetProperty("paths");
        static string[] Headers(JsonElement operation) =>
            operation.TryGetProperty("parameters", out var parameters)
                ? parameters.EnumerateArray().Where(p => p.GetProperty("in").GetString() == "header" &&
                    p.GetProperty("required").GetBoolean()).Select(p => p.GetProperty("name").GetString()!).Order().ToArray()
                : [];

        var answer = paths.GetProperty("/api/attempts/{id}/answers").GetProperty("post");
        Assert.Equal(new[] { "X-CSRF-Token", "X-Quiz-Epoch", "X-Quiz-Tab" }, Headers(answer));
        Assert.True(answer.GetProperty("responses").TryGetProperty("409", out _));
        Assert.Empty(Headers(paths.GetProperty("/api/attempts/{id}/result").GetProperty("get")));
        Assert.Empty(Headers(paths.GetProperty("/api/auth/csrf").GetProperty("get")));
        var settings = paths.GetProperty("/api/admin/settings").GetProperty("put");
        Assert.Equal("X-CSRF-Token", Assert.Single(Headers(settings)));
        Assert.True(settings.GetProperty("responses").TryGetProperty("403", out _));
    }

    [Fact]
    public async Task InvalidCommandsReturnFieldErrorsBeforeChangingState()
    {
        using var author = await Member();
        var draft = await Create(author, await Document());
        var endpoint = $"{Root}/{draft.Id}/publish";
        var rejected = await author.PostAsJsonAsync(endpoint, new { draft.Revision, visibility = "public" });
        await FieldError(rejected, "ConfirmPublic");
        var published = await Publish(author, draft);
        Assert.Equal(1, published.Variant);
        await FieldError(await author.PostAsJsonAsync("/api/runs/join",
            new { code = "012 345", key = Guid.NewGuid() }), "Code");
        await FieldError(await author.PostAsJsonAsync($"{Root}/{draft.Id}/runs",
            new { live = new { }, closesAt = DateTimeOffset.UtcNow.AddMinutes(10) }), "closesAt");
        await FieldError(await author.PostAsJsonAsync($"{Root}/{draft.Id}/attempts",
            new { requestId = Guid.Empty, tabId = Guid.NewGuid(), published.VersionId }), "requestId");
    }

    private static async Task FieldError(HttpResponseMessage response, string key)
    {
        Assert.Equal(BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(400, json.GetProperty("status").GetInt32());
        Assert.Single(json.GetProperty("errors").GetProperty(key).EnumerateArray());
    }

    [Fact]
    public async Task AccountAndAdministrationKeepPrivateFieldsOutOfResponses()
    {
        using var guest = Guest();
        Assert.Equal(NoContent, (await guest.GetAsync("/api/auth/session")).StatusCode);
        Assert.Equal(Unauthorized, (await guest.GetAsync("/api/auth/me")).StatusCode);
        using var user = await Member();
        var profile = await Read<JsonElement>(await user.GetAsync("/api/auth/me"));
        var session = await Read<JsonElement>(await user.GetAsync("/api/auth/session"));
        Assert.True(JsonElement.DeepEquals(profile, session));
        Assert.True(profile.GetProperty("hasPassword").GetBoolean());
        Assert.False(profile.GetProperty("googleLinked").GetBoolean());
        Assert.False(profile.TryGetProperty("securityStamp", out _));
        Assert.False(profile.TryGetProperty("passwordHash", out _));
        Assert.Equal(Forbidden, (await user.GetAsync("/api/admin/users")).StatusCode);
        var id = profile.GetProperty("id").GetGuid();
        await FieldError(await Client.PutAsJsonAsync($"/api/admin/users/{id}/role",
            new { role = "SuperAdmin" }), "Role");
        var role = await Read<JsonElement>(await Client.GetAsync($"/api/admin/users/{id}/role"));
        Assert.Equal("User", role.GetProperty("role").GetString());
    }

    [Fact]
    public async Task LiveCheckCreateAndJoinHaveSeparateResponseContracts()
    {
        using var author = await Member();
        using var guest = Guest();
        var draft = await Create(author, await Document());
        var published = await Publish(author, draft, "private");
        var path = $"{Root}/{draft.Id}/runs";
        var input = new { live = new { lateJoin = true } };
        var check = await Read<JsonElement>(await author.PostAsJsonAsync(path + "?check=true", input));
        Assert.Equal(published.VersionId, check.GetProperty("id").GetGuid());
        Assert.False(check.TryGetProperty("run", out _));
        var created = await Read<JsonElement>(await author.PostAsJsonAsync(path, input));
        var run = created.GetProperty("run");
        Assert.True(run.GetProperty("capacity").GetInt32() > 0);
        Assert.True(run.GetProperty("live").GetBoolean());
        Assert.True(run.GetProperty("rules").GetProperty("game").GetBoolean());
        Assert.Equal(published.VersionId, run.GetProperty("versionId").GetGuid());
        var code = run.GetProperty("code").GetString()!;
        Assert.Matches("^[0-9]{6}$", code);
        await RefreshCsrfAsync(guest);
        var joined = await Read<JsonElement>(await guest.PostAsJsonAsync("/api/runs/join",
            new { code = code.Insert(3, " "), name = "Guest" }));
        Assert.Equal(run.GetProperty("id").GetGuid(), joined.GetProperty("runId").GetGuid());
        Assert.NotEqual(Guid.Empty, joined.GetProperty("seatId").GetGuid());
        Assert.False(joined.TryGetProperty("key", out _));
    }
}
