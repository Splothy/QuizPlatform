using Amazon.Runtime;
using Microsoft.Extensions.Configuration;

namespace Infrastructure.Settings;

public sealed class MediaStorageSettings
{
    public string Provider { get; }
    public long CapacityBytes => Provider == "Supabase" ? 1_000_000_000L : 10_000_000_000L;
    internal string? ServiceUrl { get; }
    internal string? Region { get; }
    internal string? Bucket { get; }
    internal BasicAWSCredentials? Credentials { get; }

    public MediaStorageSettings(IConfiguration configuration)
    {
        var supabase = configuration.GetSection("SupabaseStorage");
        var r2 = configuration.GetSection("R2");
        var useSupabase = supabase.Exists();
        if (useSupabase && r2.Exists())
            throw new InvalidOperationException("Configure only one of SupabaseStorage and R2.");
        var section = useSupabase ? supabase : r2;
        if (!section.Exists())
        {
            Provider = "Local";
            return;
        }

        string Required(string key) => section[key] is { } value && !string.IsNullOrWhiteSpace(value)
            ? value.Trim() : throw new InvalidOperationException($"Missing {section.Key}:{key}.");
        if (useSupabase)
        {
            Provider = "Supabase";
            var project = Required("ProjectRef");
            if (project.Length != 20 || !project.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)))
                throw new InvalidOperationException("Invalid SupabaseStorage:ProjectRef.");
            ServiceUrl = $"https://{project}.storage.supabase.co/storage/v1/s3";
            Region = Required("Region");
            if (!Region.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
                throw new InvalidOperationException("Invalid SupabaseStorage:Region.");
        }
        else
        {
            Provider = "R2";
            var account = Required("AccountId");
            if (account.Length != 32 || !account.All(char.IsAsciiHexDigit))
                throw new InvalidOperationException("Invalid R2 AccountId.");
            ServiceUrl = $"https://{account}.r2.cloudflarestorage.com";
            Region = "auto";
        }
        Bucket = Required("Bucket");
        Credentials = new BasicAWSCredentials(Required("AccessKeyId"), Required("SecretAccessKey"));
    }
}
