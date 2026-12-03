using System.ComponentModel.DataAnnotations;

namespace DocuSense.Api.Models;

public sealed class SearchRequest
{
    [Required, StringLength(2000)]
    public string Question { get; init; } = "";

    public string? DocumentName { get; init; }

    [Range(1, 10)]
    public int Limit { get; init; } = 3;
}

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