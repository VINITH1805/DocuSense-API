using System.Net.Http.Json;

namespace DocuSense.Api.Services;

public sealed class GeminiEmbeddingClient(HttpClient http)
{
    private const string Model = "gemini-embedding-001";
    private const int Dimensions = 3072;

    public async Task<float[]> EmbedQuestionAsync(
        string question,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            model = $"models/{Model}",
            content = new { parts = new[] { new { text = question } } },
            taskType = "RETRIEVAL_QUERY",
            outputDimensionality = Dimensions
        };

        using var response = await http.PostAsJsonAsync(
            $"models/{Model}:embedContent", payload, cancellationToken);

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(
            cancellationToken: cancellationToken);

        var values = result?.Embedding?.Values;
        if (values is null || values.Length != Dimensions)
            throw new InvalidDataException(
                $"Expected {Dimensions} embedding values, received {values?.Length ?? 0}.");

        return values;
    }

    private sealed record EmbeddingResponse(EmbeddingData? Embedding);
    private sealed record EmbeddingData(float[]? Values);
}