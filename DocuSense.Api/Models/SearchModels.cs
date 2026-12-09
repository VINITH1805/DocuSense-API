namespace DocuSense.Api.Models;

public sealed record SearchHit(
    string DocumentName,
    int PageNumber,
    int EndPageNumber,
    int? ChunkIndex,
    string ChunkText,
    double CosineDistance)
{
    public Guid DocumentId { get; init; }
};