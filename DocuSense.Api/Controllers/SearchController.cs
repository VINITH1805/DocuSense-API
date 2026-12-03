using DocuSense.Api.Auth;
using DocuSense.Api.Models;
using DocuSense.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace DocuSense.Api.Controllers;

[ApiController]
[Route("api/search")]
public sealed class SearchController(
    DocumentSearchService search,
    OwnedDocuments owned) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<List<SearchHit>>> Search(
    [FromBody] OwnedSearchRequest request,
    CancellationToken cancellationToken)
    {
        if (request.DocumentId == Guid.Empty)
            return BadRequest("Choose a document.");

        var ownerId = User.OwnerId();

        if (!await owned.ContainsAsync(request.DocumentId, ownerId, cancellationToken))
            return NotFound();

        var hits = await search.SearchAsync(
            request.Question.Trim(),
            request.DocumentId,
            ownerId,
            request.Limit,
            cancellationToken);

        return Ok(hits);
    }
}