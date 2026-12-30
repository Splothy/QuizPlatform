using System.Net.Http.Json;
using System.Text.Json;
using Application.Quizzes.Play;
using Domain.Quizzes.Editor;
using Domain.Quizzes.Play;
using Tests.Common;

namespace Api.Tests.Integration;

public abstract class PlayApiTest(IntegrationTestWebFactory factory) : QuizApiTest(factory)
{
    protected static async Task<JsonElement> Run(HttpClient owner, Guid quiz, PlayRules rules)
        => (await Post(owner, $"{Root}/{quiz}/runs", new CreateRun(rules))).GetProperty("run");

    protected static async Task<JsonElement> ByCode(HttpClient http, JsonElement run)
    {
        var code = run.GetProperty("code").GetString()!;
        var joined = await Post(http, "/api/runs/join", new { code = code.Insert(3, " ") });
        var tab = Guid.NewGuid();
        SetTab(http, tab);
        return await Post(http, $"/api/runs/{joined.GetProperty("runId")}/attempts",
            new StartInput(Guid.NewGuid(), tab, joined.GetProperty("versionId").GetGuid(), joined.GetProperty("key").GetGuid()));
    }

    protected async Task<HttpClient> Visitor()
    {
        var guest = Guest();
        await RefreshCsrfAsync(guest);
        return guest;
    }

    protected static void SetTab(HttpClient browser, Guid tab, int epoch = 1)
    {
        browser.DefaultRequestHeaders.Remove("X-Quiz-Tab");
        browser.DefaultRequestHeaders.Remove("X-Quiz-Epoch");
        browser.DefaultRequestHeaders.Add("X-Quiz-Tab", tab.ToString());
        browser.DefaultRequestHeaders.Add("X-Quiz-Epoch", epoch.ToString());
    }

    protected static async Task<JsonElement> Get(HttpClient http, string path)
        => await Read<JsonElement>(await http.GetAsync(path));

    protected static async Task<JsonElement> Post(HttpClient http, string path, object input)
        => await Read<JsonElement>(await http.PostAsJsonAsync(path, input));

    protected static string AttemptPath(JsonElement json) => "/api/attempts/" + json.GetProperty("attemptId").GetGuid();

    protected internal static async Task<JsonElement> Start(HttpClient http, Guid quiz)
    {
        var tab = Guid.NewGuid();
        SetTab(http, tab);
        var rules = await Get(http, $"{Root}/{quiz}/rules");
        return await Post(http, $"{Root}/{quiz}/attempts",
            new StartInput(Guid.NewGuid(), tab, rules.GetProperty("versionId").GetGuid()));
    }

    protected internal static AnswerInput Pick(Prompt q, int index = 0, int revision = 0, bool confirm = true)
        => new(q.Id, Guid.NewGuid(), revision, new ResponseInput([q.Options![index].Id]), confirm);
}
