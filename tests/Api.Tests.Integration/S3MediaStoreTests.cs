using Amazon.Runtime;
using Infrastructure.Editor;
using Infrastructure.Settings;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Api.Tests.Integration;

public sealed class S3MediaStoreTests
{
    private static IConfigurationRoot Storage(string section)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config[section + ":Bucket"] = "quiboo-images";
        config[section + ":AccessKeyId"] = "test";
        config[section + ":SecretAccessKey"] = "test-only";
        if (section == "R2")
            config["R2:AccountId"] = new string('a', 32);
        else
        {
            config["SupabaseStorage:ProjectRef"] = "abcdefghijklmnopqrst";
            config["SupabaseStorage:Region"] = "eu-central-1";
        }
        return config;
    }

    [Fact]
    public void Only_empty_storage_configuration_selects_local_files()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        Assert.Equal("Local", new MediaStorageSettings(config).Provider);
        config["SupabaseStorage:Bucket"] = "quiboo-images";
        Assert.Throws<InvalidOperationException>(() => new MediaStorageSettings(config));
        config = Storage("R2");
        config["SupabaseStorage:Bucket"] = "other";
        Assert.Throws<InvalidOperationException>(() => new MediaStorageSettings(config));
        config = Storage("SupabaseStorage");
        config["SupabaseStorage:ProjectRef"] = "invalid.example/path";
        Assert.Throws<InvalidOperationException>(() => new MediaStorageSettings(config));
        config = Storage("SupabaseStorage");
        config["SupabaseStorage:SecretAccessKey"] = " ";
        Assert.Throws<InvalidOperationException>(() => new MediaStorageSettings(config));
    }

    [Theory]
    [InlineData("SupabaseStorage", "Supabase", 1_000_000_000L, "https://abcdefghijklmnopqrst.storage.supabase.co/storage/v1/s3")]
    [InlineData("R2", "R2", 10_000_000_000L, "https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.r2.cloudflarestorage.com")]
    public async Task Private_object_roundtrip_uses_the_configured_endpoint(string section, string name, long capacity, string endpoint)
    {
        var settings = new MediaStorageSettings(Storage(section));
        Assert.Equal(name, settings.Provider);
        Assert.Equal(capacity, settings.CapacityBytes);
        var handler = new Capture();
        using var store = new S3MediaStore(settings, new Transport(handler));
        byte[] data = [137, 80, 78, 71, 13, 10, 26, 10];
        await store.PutAsync("test.png", data, default);
        Assert.Equal(data, await store.ReadAsync("test.png", default));
        await store.DeleteAsync("test.png", default);
        Assert.Equal(new[] { "PUT", "GET", "DELETE" }, handler.Methods);
        Assert.All(handler.Urls, url => Assert.Equal(endpoint + "/quiboo-images/test.png", url));
    }

    private sealed class Transport(Capture handler) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, false);
        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
    }

    private sealed class Capture : HttpMessageHandler
    {
        public List<string> Methods { get; } = [];
        public List<string> Urls { get; } = [];
        private byte[] data = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Methods.Add(request.Method.Method);
            Urls.Add(request.RequestUri!.GetLeftPart(UriPartial.Path));
            Assert.True(request.Headers.Contains("Authorization"));
            if (request.Method == HttpMethod.Put) data = await request.Content!.ReadAsByteArrayAsync(token);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(request.Method == HttpMethod.Get ? data : [])
            };
        }
    }
}
