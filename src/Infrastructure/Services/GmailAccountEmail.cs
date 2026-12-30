using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text;
using Infrastructure.Administration;

namespace Infrastructure.Services;

public sealed class GmailAccountEmail(HttpClient client, GmailSender sender, TechnicalCounters counters) : AccountEmail
{
    protected override async Task SendMessageAsync(string email, string subject, string text, CancellationToken cancellationToken)
    {
        var token = await sender.GetAsync(client, cancellationToken);
        var body = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        var message = string.Join("\r\n",
            $"From: {new MailAddress(sender.Address!).Address}",
            $"To: {new MailAddress(email).Address}",
            $"Subject: Quiboo - {subject}",
            "MIME-Version: 1.0", "Content-Type: text/plain; charset=UTF-8",
            "Content-Transfer-Encoding: base64", "", body);
        var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes(message))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0) token = await sender.GetAsync(client, cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Post,
                "https://gmail.googleapis.com/gmail/v1/users/me/messages/send");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Value);
            request.Content = JsonContent.Create(new { raw });
            using var sent = await client.SendAsync(request, cancellationToken);
            if (sent.StatusCode == HttpStatusCode.Unauthorized)
            {
                sender.Reject(token);
                if (attempt == 0) continue;
            }
            // An ambiguous delivery error must not cause a duplicate email.
            sender.CheckResponse(sent);
            counters.EmailSent();
            return;
        }
    }
}
