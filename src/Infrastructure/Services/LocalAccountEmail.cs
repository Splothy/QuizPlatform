namespace Infrastructure.Services;

// Only registered for the explicitly enabled local development mailbox.
public sealed class LocalAccountEmail : AccountEmail
{
    protected override async Task SendMessageAsync(string email, string subject, string text,
        CancellationToken cancellationToken)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("Local mailbox unavailable.");
        var folder = Path.Combine(root, "Quiboo", "Mail");
        try
        {
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
            else Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

            var name = $"{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}_{Guid.NewGuid():N}.txt";
            await File.WriteAllTextAsync(Path.Combine(folder, name),
                $"Quiboo · {subject}\n{email}\n\n{text}\n", cancellationToken);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Local mailbox unavailable.", error);
        }
    }
}
