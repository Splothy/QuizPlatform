using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Infrastructure.Administration;
using Infrastructure.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Api.Tests.Integration;

public sealed class GmailAccountEmailTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock clock = new();
    private readonly TechnicalCounters counters = new(TimeProvider.System);

    private GmailAccountEmail Create(HttpClient http)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Gmail:ClientId"] = "client", ["Gmail:ClientSecret"] = "secret",
            ["Gmail:Sender"] = "sender@example.test", ["Gmail:RefreshToken"] = "refresh"
        }).Build();
        return new GmailAccountEmail(http, new GmailSender(configuration, clock), counters);
    }

    [Fact]
    public async Task UsesTheSenderTokenAndSendsBase64UrlMime()
    {
        using var handler = new GmailHandler();
        using var http = new HttpClient(handler);
        var gmail = Create(http);
        await gmail.SendAsync("to@example.test", "012345", false, default);
        handler.Deliver = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        await Assert.ThrowsAsync<HttpRequestException>(() => gmail.SendAsync("to@example.test", "012345", false, default));
        Assert.Equal(1, handler.Tokens);
        Assert.Equal(2, handler.Messages);
        Assert.Equal(1, counters.Today().Emails);
        Assert.Contains("To: to@example.test", handler.Message);
        Assert.Contains("From: sender@example.test", handler.Message);
        var body = handler.Message.Split("\r\n\r\n")[1];
        Assert.Contains("012345", Encoding.UTF8.GetString(Convert.FromBase64String(body)));
    }

    private static HttpResponseMessage Token(int number, int lifetime = 3600)
        => new() { Content = JsonContent.Create(new { access_token = $"sender-{number}", expires_in = lifetime }) };

    [Fact]
    public async Task CancellingOneWaiterDoesNotCancelTheSharedRefreshAndExpiryUsesTheProviderLifetime()
    {
        var refresh = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new GmailHandler { Refresh = i => i == 1 ? refresh.Task : Task.FromResult(Token(i)) };
        using var http = new HttpClient(handler);
        var gmail = Create(http);
        using var stop = new CancellationTokenSource();
        var first = gmail.SendAsync("one@example.test", "012345", false, stop.Token);
        var others = Enumerable.Range(0, 20).Select(i =>
            gmail.SendChangeCodeAsync($"test{i}@example.test", "012345", true, default)).ToArray();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(5)));
        refresh.SetResult(Token(1, 100));
        await Task.WhenAll(others);
        clock.Now = clock.Now.AddSeconds(89);
        await gmail.NotifyPasswordChangedAsync("to@example.test", default);
        Assert.Equal(1, handler.Tokens);
        clock.Now = clock.Now.AddSeconds(1);
        await gmail.NotifyEmailChangedAsync("to@example.test", default);
        Assert.Equal(2, handler.Tokens);
        Assert.Equal(22, handler.Messages);
    }

    [Fact]
    public async Task LateUnauthorizedDoesNotInvalidateNewCredentialsAndRetriesOnlyOnce()
    {
        var late = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new GmailHandler();
        using var http = new HttpClient(handler);
        var gmail = Create(http);
        handler.Deliver = value =>
        {
            if (value == "sender-2") return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            if (entered.TrySetResult()) return late.Task;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        };
        var first = gmail.NotifyPasswordChangedAsync("one@example.test", default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await gmail.NotifyPasswordChangedAsync("two@example.test", default);
        late.SetResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await first;
        Assert.Equal(2, handler.Tokens);
        Assert.Equal(4, handler.Messages);
        Assert.Equal(2, counters.Today().Emails);
        handler.Deliver = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        await Assert.ThrowsAsync<HttpRequestException>(() => gmail.NotifyEmailChangedAsync("to@example.test", default));
        Assert.Equal(3, handler.Tokens);
        Assert.Equal(6, handler.Messages);
        Assert.Equal(2, counters.Today().Emails);
    }

    [Fact]
    public async Task FailedRefreshIsSharedButDoesNotPoisonLaterRequests()
    {
        var refresh = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new GmailHandler { Refresh = i => i == 1 ? refresh.Task : Task.FromResult(Token(i)) };
        using var http = new HttpClient(handler);
        var gmail = Create(http);
        var batch = Enumerable.Range(1, 10).Select(i =>
            gmail.SendAsync($"test{i}@example.test", "012345", false, default)).ToArray();
        refresh.SetResult(new HttpResponseMessage(HttpStatusCode.BadRequest));
        foreach (var task in batch) await Assert.ThrowsAsync<HttpRequestException>(() => task);
        Assert.Equal(1, handler.Tokens);
        Assert.Equal(0, handler.Messages);
        await gmail.SendInvitationAsync("to@example.test", Guid.NewGuid(), "012345", default);
        Assert.Equal(2, handler.Tokens);
        Assert.Equal(1, counters.Today().Emails);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task InvalidOrAlreadyExpiredCredentialsAreNeverUsed(int lifetime)
    {
        using var handler = new GmailHandler();
        using var http = new HttpClient(handler);
        var gmail = Create(http);
        handler.Refresh = i =>
        {
            clock.Now = clock.Now.AddSeconds(6);
            return Task.FromResult(Token(i, lifetime));
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => gmail.NotifyEmailChangedAsync("to@example.test", default));
        Assert.Equal(0, handler.Messages);
        handler.Refresh = null;
        await gmail.NotifyEmailChangedAsync("to@example.test", default);
        Assert.Equal(2, handler.Tokens);
        Assert.Equal(1, handler.Messages);
    }

    [Fact]
    public async Task DeliveryTimeoutDoesNotReplayTheMessageOrCountItAsSent()
    {
        using var handler = new GmailHandler { Deliver = _ => throw new TaskCanceledException("Mail timeout") };
        using var http = new HttpClient(handler);
        var gmail = Create(http);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gmail.SendAsync("to@example.test", "012345", false, default));
        Assert.Equal(1, handler.Messages);
        Assert.Equal(0, counters.Today().Emails);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetryAfterStopsNewRequestsWithoutReplayingMessages(bool oauth)
    {
        using var handler = new GmailHandler();
        using var http = new HttpClient(handler);
        var gmail = Create(http);
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
        if (oauth) handler.Refresh = _ => Task.FromResult(limited);
        else handler.Deliver = _ => Task.FromResult(limited);
        Task Send() => gmail.SendAsync("to@example.test", "012345", true, default);
        await Assert.ThrowsAsync<HttpRequestException>(Send);
        handler.Refresh = null;
        handler.Deliver = null;
        clock.Now = clock.Now.AddSeconds(29);
        await Assert.ThrowsAsync<HttpRequestException>(Send);
        Assert.Equal(1, handler.Tokens);
        Assert.Equal(oauth ? 0 : 1, handler.Messages);
        Assert.Equal(0, counters.Today().Emails);
        clock.Now = clock.Now.AddSeconds(1);
        await Send();
        Assert.Equal(1, counters.Today().Emails);
    }

    private sealed class GmailHandler : HttpMessageHandler
    {
        public int Tokens;
        public int Messages;
        public Func<int, Task<HttpResponseMessage>>? Refresh { get; set; }
        public Func<string, Task<HttpResponseMessage>>? Deliver { get; set; }
        public string Message { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            if (request.RequestUri!.Host == "oauth2.googleapis.com")
            {
                Assert.Contains("refresh_token=refresh", await request.Content!.ReadAsStringAsync(token));
                var number = Interlocked.Increment(ref Tokens);
                return Refresh == null ? Token(number) : await Refresh(number).WaitAsync(token);
            }
            Assert.Equal("https://gmail.googleapis.com/gmail/v1/users/me/messages/send", request.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Interlocked.Increment(ref Messages);
            var json = await request.Content!.ReadFromJsonAsync<JsonElement>(token);
            Message = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(json.GetProperty("raw").GetString()!));
            return Deliver == null ? new HttpResponseMessage(HttpStatusCode.OK) :
                await Deliver(request.Headers.Authorization.Parameter!).WaitAsync(token);
        }
    }
}
