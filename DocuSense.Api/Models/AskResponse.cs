namespace DocuSense.Api.Models;

public sealed record AnswerSource(
    string DocumentName,
    int PageNumber,
    int EndPageNumber,
    int? ChunkIndex,
    string Quote)
{
    public Guid DocumentId { get; init; }
};

public sealed record AskResponse(string Answer, AnswerSource? Source)
{
    public static AskResponse InsufficientEvidence() =>
        new("I couldn't find that information in the retrieved passages.", null);
}