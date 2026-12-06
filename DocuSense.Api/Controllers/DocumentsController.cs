using DocuSense.Api.Auth;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace DocuSense.Api.Controllers;

public sealed record IndexedDocument(Guid DocumentId, string DocumentName, long ChunkCount, int LastIndexedPage,
    string Status, string? IndexingError, bool HasOriginal);

[ApiController]
[Route("api/documents")]
public sealed class DocumentsController(NpgsqlDataSource dataSource) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<IndexedDocument>>> List(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT d.DocumentId, d.OriginalName, COUNT(c.DocumentId),
                   COALESCE(MAX(COALESCE(c.EndPageNumber, c.PageNumber)), 0)::integer,
                   CASE WHEN d.DeleteRequestedAt IS NULL THEN d.Status ELSE 'Deleting' END,
                   d.IndexingError, d.StorageKey IS NOT NULL
            FROM Documents d LEFT JOIN DocumentChunks c ON c.DocumentId = d.DocumentId
            WHERE d.OwnerId = @owner
            GROUP BY d.DocumentId, d.OriginalName, d.Status, d.IndexingError
            ORDER BY d.OriginalName, d.DocumentId
            """;
        await using var command = dataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("owner", User.OwnerId());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var documents = new List<IndexedDocument>();
        while (await reader.ReadAsync(cancellationToken))
        {
            documents.Add(new IndexedDocument(
                reader.GetGuid(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt32(3),
                reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetBoolean(6)));
        }
        return Ok(documents);
    }
}
