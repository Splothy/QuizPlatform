using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Application.Accounts;
using Infrastructure.Administration;
using Infrastructure.Persistence;
using Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tests.Common;
using Xunit;
using Xunit.Abstractions;
using static System.Net.HttpStatusCode;

namespace Api.Tests.Integration;

public sealed class RegistrationLoadTests(IntegrationTestWebFactory factory, ITestOutputHelper output)
    : IClassFixture<IntegrationTestWebFactory>
{
    [Fact, Trait("Category", "Load")]
    public async Task RegistrationBurstSharesSenderAuthorizationAndLimitsResends()
    {
        var gmail = new Sender();
        await using var api = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Gmail:ClientId", "client").UseSetting("Gmail:ClientSecret", "secret")
                .UseSetting("Gmail:Sender", "sender@example.test").UseSetting("Gmail:RefreshToken", "refresh");
            builder.ConfigureTestServices(services => services.AddHttpClient<IAccountEmail, GmailAccountEmail>()
                .ConfigurePrimaryHttpMessageHandler(() => gmail));
        });
        using var client = api.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        await BaseIntegrationTest.RefreshCsrfAsync(client);
        var inputs = Enumerable.Range(1, 30).Select(i => new
        {
            email = $"burst{i}@example.test", password = "Testing-Only-942", nickname = $"Player{i}",
            firstName = "Test", lastName = "Player", profileType = "Student"
        }).ToArray();
        const string path = "/api/auth/register";
        var start = Stopwatch.GetTimestamp();
        var first = await Task.WhenAll(inputs.Select(input => client.PostAsJsonAsync(path, input)));
        var elapsed = Stopwatch.GetElapsedTime(start);
        Assert.All(first, result => Assert.Equal(Accepted, result.StatusCode));

        start = Stopwatch.GetTimestamp();
        var repeated = await Task.WhenAll(inputs.Select(input =>
            client.PostAsJsonAsync(path, input with { email = input.email.ToUpperInvariant() })));
        output.WriteLine($"REGISTRATION firstMs={elapsed.TotalMilliseconds:F0} repeatMs={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F0} " +
            $"tokens={gmail.Tokens} messages={gmail.Messages}");
        Assert.All(repeated, result => Assert.Equal(TooManyRequests, result.StatusCode));
        // The 61st request is for a new address and only the per-endpoint IP limit applies.
        using var blocked = await client.PostAsJsonAsync(path, inputs[0] with { email = "new@example.test" });
        Assert.Equal(TooManyRequests, blocked.StatusCode);
        Assert.Equal(inputs.Length, gmail.Messages);
        Assert.Equal(1, gmail.Tokens);
        Assert.Equal(inputs.Length, api.Services.GetRequiredService<TechnicalCounters>().Today().Emails);
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(inputs.Length, await db.EmailChallenges.CountAsync());
        Assert.False(await db.Users.AnyAsync(u => u.Email != null && u.Email.StartsWith("burst")));

        // Read the codes from the outgoing messages exactly as a recipient would.
        var confirmations = await Task.WhenAll(first.Select(async (response, index) =>
        {
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            var requestId = body.GetProperty("requestId").GetGuid();
            var code = gmail.Codes[inputs[index].email];
            return await client.PostAsJsonAsync("/api/auth/verify-email", new { requestId, code });
        }));
        Assert.All(confirmations, result => Assert.Equal(NoContent, result.StatusCode));
        Assert.False(await db.EmailChallenges.AnyAsync());
        Assert.Equal(inputs.Length, await db.Users.CountAsync(u => u.Email != null &&
            u.Email.StartsWith("burst") && u.EmailConfirmed && u.RegistrationMethod == "email"));
    }

    private sealed class Sender : HttpMessageHandler
    {
        public int Tokens;
        public int Messages;
        public ConcurrentDictionary<string, string> Codes { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.Host == "oauth2.googleapis.com")
            {
                Interlocked.Increment(ref Tokens);
                await Task.Delay(50, token);
                return new HttpResponseMessage { Content = JsonContent.Create(new { access_token = "test", expires_in = 3600 }) };
            }
            Assert.Equal("gmail.googleapis.com", request.RequestUri.Host);
            Assert.Equal("Bearer test", request.Headers.Authorization!.ToString());
            Interlocked.Increment(ref Messages);
            var json = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            var message = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(json.GetProperty("raw").GetString()!));
            var address = message.Split("\r\n").Single(line => line.StartsWith("To: ", StringComparison.Ordinal))[4..];
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(message.Split("\r\n\r\n")[1]));
            Assert.True(Codes.TryAdd(address, Regex.Match(text, @"\b[0-9]{6}\b").Value));
            return new HttpResponseMessage(OK);
        }
    }
}
