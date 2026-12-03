using System.Net.Http.Headers;

namespace DocuSense.Api.Services;

public sealed class PrivatePdfStorage(HttpClient client)
{
    public const string Bucket = "docusense-originals";

    public static void Configure(HttpClient client, IConfiguration config)
    {
        var url = config["PrivateStorage:ProjectUrl"];
        var key = config["PrivateStorage:SecretKey"];
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.Host.EndsWith(".supabase.co", StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort || uri.PathAndQuery != "/" || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new InvalidOperationException("Set PrivateStorage:ProjectUrl to the hosted HTTPS project URL.");
        if (string.IsNullOrWhiteSpace(key) || !key.StartsWith("sb_secret_", StringComparison.Ordinal))
            throw new InvalidOperationException("Set PrivateStorage:SecretKey to a Supabase server secret.");
        client.BaseAddress = new Uri(uri, "storage/v1/object/");
        client.DefaultRequestHeaders.Add("apikey", key);
        client.Timeout = TimeSpan.FromSeconds(60);
    }

    public async Task StoreAsync(string key, Stream pdf, long length, CancellationToken ct)
    {
        using var body = new StreamContent(pdf);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        body.Headers.ContentLength = length;
        using var response = await client.PostAsync($"{Bucket}/{key}", body, ct);
        response.EnsureSuccessStatusCode();
    }
}
