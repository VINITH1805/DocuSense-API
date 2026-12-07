using DocuSense.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace DocuSense.Api.Controllers;

[ApiController, Authorize]
[Route("api/documents/{id:guid}/reader")]
public sealed class DocumentReaderController(NpgsqlDataSource db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct, int position = 1,
        string? search = null, int? chunk = null)
    {
        if (position < 1 || search?.Length > 200) return BadRequest();
        const string sql = """
            WITH owned AS (
                SELECT DocumentId FROM Documents
                WHERE DocumentId = @id AND OwnerId = @owner
                  AND Status = 'Ready' AND DeleteRequestedAt IS NULL
            ), matches AS (
                SELECT c.ChunkIndex, c.PageNumber, c.EndPageNumber, c.ChunkText,
                       ROW_NUMBER() OVER (ORDER BY c.ChunkIndex, c.PageNumber) AS pos
                FROM DocumentChunks c JOIN owned USING (DocumentId)
                WHERE @term = '' OR strpos(lower(c.ChunkText), lower(@term)) > 0
            )
            SELECT (SELECT COUNT(*) FROM matches) AS total, m.pos, m.ChunkIndex,
                   m.PageNumber, m.EndPageNumber, m.ChunkText
            FROM owned LEFT JOIN matches m ON
                CASE WHEN @anchor IS NULL THEN m.pos = @position ELSE m.ChunkIndex = @anchor END
            ORDER BY m.pos LIMIT 1
            """;
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("owner", User.OwnerId());
        cmd.Parameters.AddWithValue("term", search?.Trim() ?? "");
        cmd.Parameters.AddWithValue("position", position);
        cmd.Parameters.Add("anchor", NpgsqlTypes.NpgsqlDbType.Integer).Value = (object?)chunk ?? DBNull.Value;
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return NotFound();
        var total = row.GetInt64(0);
        if (row.IsDBNull(1)) return Ok(new { total });
        return Ok(new { total, passage = new {
            position = row.GetInt64(1), chunkIndex = row.GetInt32(2), pageNumber = row.GetInt32(3),
            endPageNumber = row.IsDBNull(4) ? row.GetInt32(3) : row.GetInt32(4), text = row.GetString(5)
        } });
    }
}
