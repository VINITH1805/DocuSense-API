using System.Net.Http.Headers;
using System.Text.Json;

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

    public async Task DeleteOriginalAsync(string key, CancellationToken ct)
    {
        // Supabase's remove operation takes exact object names. A successful empty
        // result means the requested key was already absent (including on retry).
        using var request = new HttpRequestMessage(HttpMethod.Delete, Bucket)
        {
            Content = JsonContent.Create(new { prefixes = new[] { key } })
        };
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var objects = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (objects.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Unexpected storage deletion response.");
        if (objects.GetArrayLength() == 0)
        {
            // An empty batch is also possible with a misconfigured bucket. Confirm
            // the expected bucket exists before dropping the last copy of the key.
            using var bucket = await client.GetAsync($"../bucket/{Bucket}", ct);
            bucket.EnsureSuccessStatusCode();
            var info = await bucket.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (!info.TryGetProperty("id", out var id) || id.GetString() != Bucket)
                throw new InvalidOperationException("Unexpected storage bucket.");
        }
        else if (objects.GetArrayLength() != 1 ||
            !objects[0].TryGetProperty("name", out var name) || name.GetString() != key)
        {
            throw new InvalidOperationException("Unexpected deleted object.");
        }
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
