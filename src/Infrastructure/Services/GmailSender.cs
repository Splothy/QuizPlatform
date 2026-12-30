using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Services;

// One configured mailbox per API process. This is independent of Google sign-in.
public sealed class GmailSender(IConfiguration configuration, TimeProvider clock)
{
    private sealed record OAuthToken([property: JsonPropertyName("access_token")] string? Value,
        [property: JsonPropertyName("expires_in")] int LifetimeSeconds);

    internal sealed class Access(string value, DateTimeOffset refreshAt)
    {
        public string Value => value;
        public DateTimeOffset RefreshAt => refreshAt;
    }

    private readonly string? clientId = configuration["Gmail:ClientId"];
    private readonly string? secret = configuration["Gmail:ClientSecret"];
    private readonly string? refreshToken = configuration["Gmail:RefreshToken"];
    internal string? Address { get; } = configuration["Gmail:Sender"];
    private readonly Lock gate = new();
    private Task<Access>? current;
    private DateTimeOffset retryAt;

    internal Task<Access> GetAsync(HttpClient client, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (now < retryAt) throw new HttpRequestException("Gmail temporarily unavailable.");
            if (current == null || current.IsCompleted &&
                (!current.IsCompletedSuccessfully || current.Result.RefreshAt <= now))
                current = RefreshAsync(client, now);
            // A cancelled registration stops waiting without cancelling the other callers.
            return current.WaitAsync(token);
        }
    }

    internal void Reject(Access access)
    {
        lock (gate)
        {
            // A late 401 for the old token must not discard a newer refresh.
            if (current is { IsCompletedSuccessfully: true } && current.Result == access)
                current = null;
        }
    }

    internal void CheckResponse(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable
            && response.Headers.RetryAfter is { } delay)
        {
            var until = delay.Date ?? clock.GetUtcNow() + delay.Delta!.Value;
            lock (gate)
                if (until > retryAt) retryAt = until;
        }
        response.EnsureSuccessStatusCode();
    }

    private async Task<Access> RefreshAsync(HttpClient client, DateTimeOffset started)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(secret) ||
            string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(Address))
            throw new InvalidOperationException("Gmail is not configured.");

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId, ["client_secret"] = secret,
            ["refresh_token"] = refreshToken, ["grant_type"] = "refresh_token"
        });
        // The typed client bounds this shared request with its own timeout.
        using var response = await client.PostAsync("https://oauth2.googleapis.com/token", form);
        CheckResponse(response);
        var result = await response.Content.ReadFromJsonAsync<OAuthToken>();
        if (result == null || string.IsNullOrWhiteSpace(result.Value) || result.LifetimeSeconds <= 0)
            throw new InvalidOperationException("Invalid Gmail token response.");
        var margin = Math.Min(60, result.LifetimeSeconds * 0.1);
        var refreshAt = started.AddSeconds(result.LifetimeSeconds - margin);
        if (refreshAt <= clock.GetUtcNow()) throw new InvalidOperationException("Expired Gmail token.");
        return new Access(result.Value, refreshAt);
    }
}
