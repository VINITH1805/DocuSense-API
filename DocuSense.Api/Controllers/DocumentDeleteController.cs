using DocuSense.Api.Auth;
using DocuSense.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace DocuSense.Api.Controllers;

[Authorize]
[ApiController]
[Route("api/documents")]
public sealed class DocumentDeleteController(NpgsqlDataSource db, PrivatePdfStorage storage,
    ILogger<DocumentDeleteController> log) : ControllerBase
{
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var owner = User.OwnerId();
        try
        {
            // This statement commits before contacting storage. A retry reuses the same marker and key.
            await using var mark = db.CreateCommand("""
                UPDATE Documents SET DeleteRequestedAt = COALESCE(DeleteRequestedAt, now())
                WHERE DocumentId = @id AND OwnerId = @owner AND StorageKey IS NOT NULL
                  AND Status IN ('Ready', 'Failed')
                RETURNING StorageKey
                """);
            mark.Parameters.AddWithValue("id", id);
            mark.Parameters.AddWithValue("owner", owner);
            if (await mark.ExecuteScalarAsync(ct) is not string key)
            {
                await using var exists = db.CreateCommand("""
                    SELECT EXISTS (SELECT FROM Documents WHERE DocumentId = @id AND OwnerId = @owner)
                    """);
                exists.Parameters.AddWithValue("id", id);
                exists.Parameters.AddWithValue("owner", owner);
                if (!(bool)(await exists.ExecuteScalarAsync(ct))!)
                    return NotFound();
                return Conflict("Only completed or failed uploads with a stored original can be deleted.");
            }

            // The upload endpoint writes only this document-specific key.
            if (key != $"{id:D}/original.pdf")
                throw new InvalidOperationException("Unexpected original storage key.");

            await storage.DeleteOriginalAsync(key, ct);

            await using var finish = db.CreateCommand("""
                DELETE FROM Documents
                WHERE DocumentId = @id AND OwnerId = @owner AND DeleteRequestedAt IS NOT NULL
                  AND StorageKey = @key
                """);
            finish.Parameters.AddWithValue("id", id);
            finish.Parameters.AddWithValue("owner", owner);
            finish.Parameters.AddWithValue("key", key);
            // Children cascade in this statement. A concurrent retry may already have finished.
            await finish.ExecuteNonQueryAsync(ct);
            return NoContent();
        }
        catch (Exception ex) when (ex is NpgsqlException or HttpRequestException or TimeoutException
            or OperationCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            log.LogWarning("Delete {DocumentId} could not be confirmed. Error {ErrorType}, upstream HTTP {HttpStatus}.",
                id, ex.GetType().Name, (ex as HttpRequestException)?.StatusCode);
            return StatusCode(503, new { documentId = id, message = "Refresh the catalogue and retry deletion if the document remains." });
        }
    }
}
