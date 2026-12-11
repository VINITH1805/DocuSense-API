namespace DocuSense.Api.Services;

internal static class ModalIndexing
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { Timeout = TimeSpan.FromSeconds(8) };

    internal static async Task NotifyAsync(Guid documentId, IConfiguration config, ILogger log)
    {
        var address = config["Indexer:Url"];
        if (string.IsNullOrWhiteSpace(address)) return; // Local --watch or scheduled recovery.

        var key = config["Indexer:ProxyKey"];
        var secret = config["Indexer:ProxySecret"];
        if (!Uri.TryCreate(address, UriKind.Absolute, out var endpoint)
            || endpoint.Scheme != Uri.UriSchemeHttps || !endpoint.IsDefaultPort
            || !endpoint.Host.EndsWith(".modal.run", StringComparison.OrdinalIgnoreCase)
            || endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0
            || string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(secret))
        {
            log.LogWarning("Invalid indexing endpoint settings. Scheduled recovery will check {DocumentId}.", documentId);
            return;
        }

        // The Processing row is already committed. A lost acknowledgement can safely fall back to the scan.
        try
        {
            var uri = new UriBuilder(endpoint) { Query = $"document_id={documentId:D}" }.Uri;
            using var request = new HttpRequestMessage(HttpMethod.Post, uri);
            request.Headers.Add("Modal-Key", key);
            request.Headers.Add("Modal-Secret", secret);
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            if (!response.IsSuccessStatusCode)
                log.LogWarning("Indexer returned HTTP {Status} for {DocumentId}. Scheduled recovery will check it.",
                    (int)response.StatusCode, documentId);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or FormatException)
        {
            log.LogWarning("Immediate indexing could not be confirmed for {DocumentId} ({ErrorType}).",
                documentId, ex.GetType().Name);
        }
    }
}
