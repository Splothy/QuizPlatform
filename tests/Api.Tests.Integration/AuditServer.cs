using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.WebSockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Tests.Common;

namespace Api.Tests.Integration;

// Start the built API with its own Kestrel, GC, temporary media directory and pinned TLS certificate.
internal sealed class AuditServer : IAsyncDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("quiz-audit-");
    private readonly Process process = new();
    private readonly TaskCompletionSource<Uri> listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string fingerprint = "";
    private Uri origin = null!;
    private bool started;

    public TimeSpan CpuTime => process.TotalProcessorTime;
    public long PeakBytes
    {
        get
        {
            process.Refresh();
            return process.PeakWorkingSet64;
        }
    }
    public bool PinnedCpu { get; private set; }

    public async Task StartAsync(IntegrationTestWebFactory factory, int? commandTimeout = null)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(5));
        fingerprint = certificate.GetCertHashString(HashAlgorithmName.SHA256);
        var path = Path.Combine(root.FullName, "test.pfx");
        var password = Guid.NewGuid().ToString("N");
        await File.WriteAllBytesAsync(path, certificate.Export(X509ContentType.Pfx, password));

        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root.FullName, UseShellExecute = false,
            RedirectStandardOutput = true, CreateNoWindow = true
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "Api.dll"));
        // Do not inherit application secrets, storage settings or bind addresses from the workstation.
        info.Environment.Clear();
        foreach (var name in new[] { "PATH", "SystemRoot", "TEMP", "TMP", "HOME", "USERPROFILE", "DOTNET_ROOT" })
            if (Environment.GetEnvironmentVariable(name) is { } value) info.Environment[name] = value;
        info.Environment["DOTNET_PROCESSOR_COUNT"] = "2";
        info.Environment["ASPNETCORE_URLS"] = "https://127.0.0.1:0";
        info.Environment["Kestrel__Certificates__Default__Path"] = path;
        info.Environment["Kestrel__Certificates__Default__Password"] = password;
        var database = new Npgsql.NpgsqlConnectionStringBuilder(factory.TestConnectionString());
        if (commandTimeout.HasValue) database.CommandTimeout = commandTimeout.Value;
        info.Environment["ConnectionStrings__DefaultConnection"] = database.ConnectionString;
        info.Environment["Cors__AllowedOrigins__0"] = "https://localhost";
        info.Environment["Cleanup__Secret"] = factory.CleanupSecret;
        info.Environment["DataProtection__Certificate"] = IntegrationTestWebFactory.KeyCertificate;
        info.Environment["Logging__LogLevel__Default"] = "Warning";
        info.Environment["Logging__LogLevel__Microsoft.Hosting.Lifetime"] = "Information";
        process.StartInfo = info;
        process.OutputDataReceived += (_, line) =>
        {
            const string marker = "Now listening on: ";
            if (line.Data?.Trim() is { } text && text.StartsWith(marker, StringComparison.Ordinal) &&
                Uri.TryCreate(text[marker.Length..], UriKind.Absolute, out var uri) &&
                uri.Scheme == "https" && uri.Host == "127.0.0.1")
                listening.TrySetResult(uri);
        };
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => listening.TrySetException(new InvalidOperationException("Audit API exited before startup."));
        started = process.Start();
        process.BeginOutputReadLine();
        if (Environment.GetEnvironmentVariable("QUIZ_PIN_CPU") == "1")
        {
            if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
                PinTwoProcessors();
            else
                throw new PlatformNotSupportedException("This audit needs process affinity support.");
        }
        origin = await listening.Task.WaitAsync(TimeSpan.FromSeconds(45));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private void PinTwoProcessors()
    {
        // Use only CPUs already available to the child. Leave the test runner and database alone.
        var available = (ulong)(nuint)process.ProcessorAffinity;
        if (BitOperations.PopCount(available) < 2)
            throw new InvalidOperationException("Two logical processors are required for this audit.");
        var allowed = (nint)((1UL << BitOperations.TrailingZeroCount(available)) | (1UL << BitOperations.Log2(available)));
        process.ProcessorAffinity = allowed;
        process.Refresh();
        if (process.ProcessorAffinity != allowed)
            throw new InvalidOperationException("API processor affinity did not take effect.");
        PinnedCpu = true;
    }

    private bool Pinned(X509Certificate? certificate, SslPolicyErrors errors)
        => (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0 &&
            certificate?.GetCertHashString(HashAlgorithmName.SHA256) == fingerprint;

    public HttpClient Client(CookieContainer? cookies = null) => new(new HttpClientHandler
    {
        CookieContainer = cookies ?? new CookieContainer(),
        UseProxy = false, AllowAutoRedirect = false,
        ServerCertificateCustomValidationCallback = (_, certificate, _, errors) => Pinned(certificate, errors)
    }) { BaseAddress = origin };

    public async Task<WebSocket> ConnectAsync(string ticket, CancellationToken token)
    {
        var socket = new ClientWebSocket();
        socket.Options.Proxy = null;
        socket.Options.SetRequestHeader("Origin", "https://localhost");
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, errors) => Pinned(certificate, errors);
        try
        {
            await socket.ConnectAsync(new Uri($"wss://{origin.Authority}/hubs/live?access_token={ticket}"), token);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public async Task CrashAsync()
    {
        if (!started || process.HasExited) return;
        process.Kill();
        await process.WaitForExitAsync();
    }

    public async ValueTask DisposeAsync()
    {
        using (process) await CrashAsync();
        root.Delete(recursive: true);
    }
}
