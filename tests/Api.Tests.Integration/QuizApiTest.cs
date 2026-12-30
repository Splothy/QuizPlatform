using System.Net.Http.Json;
using System.Text.Json;
using Application.Quizzes.Editor;
using Domain.Accounts;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using SkiaSharp;
using Xunit;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public abstract class QuizApiTest(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    protected const string Root = "/api/quizzes";
    protected virtual HttpClient Guest() => Factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    protected async Task<HttpClient> Member(HttpClient? browser = null)
    {
        var id = Guid.NewGuid();
        var email = $"{id:N}@example.test";
        const string password = "Editor-Tests-345";
        var user = Account.Create(id, email, "Test", "Editor", id.ToString("N"), ProfileType.Teacher);
        await using var scope = Factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Account>>();
        Assert.True((await users.CreateAsync(user, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, AccountRoles.User)).Succeeded);
        var http = browser ?? Guest();
        await RefreshCsrfAsync(http);
        (await http.PostAsJsonAsync("/api/auth/login", new { email, password })).EnsureSuccessStatusCode();
        await RefreshCsrfAsync(http);
        return http;
    }

    protected static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode} " + await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    protected static Prompt Question(string type = "single") => new(Guid.NewGuid(), type, "Which?",
        [new(Guid.NewGuid(), "Yes", Correct: type == "single"), new(Guid.NewGuid(), "No")]);

    protected async Task<QuizDocument> Document(int count = 1)
    {
        var categories = await DbContext.Categories.OrderBy(c => c.Name).Take(2).ToListAsync();
        return new("Science " + Guid.NewGuid(), "Classroom", categories.Select(c => c.Id.Value).ToArray(),
            Defaults: new(Seconds: 30), Questions: Enumerable.Range(0, count).Select(_ => Question()).ToArray());
    }

    protected static async Task<DraftResult> Create(HttpClient client, QuizDocument doc)
        => await Read<DraftResult>(await client.PostAsJsonAsync(Root, doc));

    protected static async Task<PublishedResult> Publish(HttpClient client, DraftResult d, string visibility = "public",
        bool allowCopy = true) => await Read<PublishedResult>(await client.PostAsJsonAsync($"{Root}/{d.Id}/publish",
            new { d.Revision, visibility, allowCopy, confirmPublic = true }));

    protected static Task<HttpResponseMessage> Save(HttpClient client, DraftResult d, QuizDocument document)
        => client.PutAsJsonAsync($"{Root}/{d.Id}/draft", new { d.Revision, document });

    protected static async Task<HttpResponseMessage> ConditionalGet(HttpClient client, string path, string tag)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("If-None-Match", tag);
        return await client.SendAsync(request);
    }

    protected static async Task<Guid> Upload(HttpClient owner)
        => (await Read<JsonElement>(await SendFile(owner))).GetProperty("id").GetGuid();

    protected static async Task<HttpResponseMessage> SendFile(HttpClient owner)
    {
        using var bitmap = new SKBitmap(48, 48);
        bitmap.Erase(SKColors.Coral);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(encoded.ToArray()), "file", "cover.png");
        return await owner.PostAsync("/api/media", form);
    }
}
