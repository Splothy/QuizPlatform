using System.Net.Http.Json;

namespace Tests.Common;

internal sealed class TestGoogleHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var content = request.Method == HttpMethod.Post
            ? JsonContent.Create(new { access_token = "fake", token_type = "Bearer", expires_in = 3600 })
            : JsonContent.Create(new { id = "test-subject", sub = "test-subject",
                email = "google@example.test", verified_email = true });
        return Task.FromResult(new HttpResponseMessage { Content = content });
    }
}
