using System.ComponentModel.DataAnnotations;

namespace DocuSense.Api.Models;

public sealed class OwnedSearchRequest
{
    [Required, StringLength(500, MinimumLength = 1)]
    public required string Question { get; init; }

    [Required]
    public required Guid DocumentId { get; init; }

    [Range(1, 10)]
    public int Limit { get; init; } = 2;
}
