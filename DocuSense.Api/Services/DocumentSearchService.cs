using System.Text.Json;
using DocuSense.Api.Models;

namespace DocuSense.Api.Services;

public sealed class DocumentSearchService(
    GeminiEmbeddingClient gemini,
    OwnedDocuments owned)
{
    public async Task<List<SearchHit>> SearchAsync(
        string question,
        Guid documentId,
        string ownerId,
        int limit,
        CancellationToken cancellationToken)
    {
        var vector = await gemini.EmbedQuestionAsync(
            question.Trim(), cancellationToken);

        var vectorJson = JsonSerializer.Serialize(vector);

        return await owned.RankAsync(
            documentId, ownerId, vectorJson, limit, cancellationToken);
    }
}