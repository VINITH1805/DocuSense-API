using DocuSense.Api.Auth;
using DocuSense.Api.Models;
using DocuSense.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace DocuSense.Api.Controllers;

[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("expensive")]
[ApiController]
[Route("api/ask")]
public sealed class AskController(
    DocumentSearchService search,
    GeminiAnswerClient gemini,
    UsageBudget budget, OwnedDocuments owned) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<AskResponse>> Ask(
    [FromBody] OwnedSearchRequest request,
    CancellationToken cancellationToken)
    {
        if (request.DocumentId == Guid.Empty)
            return BadRequest("Choose a document.");

        var ownerId = User.OwnerId();

        if (!await owned.ContainsAsync(request.DocumentId, ownerId, cancellationToken))
            return NotFound();
        if (!await budget.AllowQuestionAsync(ownerId, cancellationToken))
            return StatusCode(429, "Daily question allowance reached (30 per UTC day).");

        var question = request.Question.Trim();

        var hits = await search.SearchAsync(
            question,
            request.DocumentId,
            ownerId,
            request.Limit,
            cancellationToken);

        var answer = await gemini.AnswerAsync(question, hits, cancellationToken);
        return Ok(answer);
    }
}