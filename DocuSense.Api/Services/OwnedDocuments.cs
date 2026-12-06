using Npgsql;
using DocuSense.Api.Models;

namespace DocuSense.Api.Services;

public sealed class OwnedDocuments(NpgsqlDataSource db)
{
    public async Task<bool> ContainsAsync(Guid documentId, string ownerId, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("""
            SELECT EXISTS (SELECT FROM Documents WHERE DocumentId = @id AND OwnerId = @owner AND Status = 'Ready' AND DeleteRequestedAt IS NULL)
            """);
        cmd.Parameters.AddWithValue("id", documentId);
        cmd.Parameters.AddWithValue("owner", ownerId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<List<SearchHit>> RankAsync(Guid documentId, string ownerId,
        string vectorJson, int limit, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(SearchSql);
        cmd.Parameters.AddWithValue("id", documentId);
        cmd.Parameters.AddWithValue("owner", ownerId);
        cmd.Parameters.AddWithValue("vector", vectorJson);
        cmd.Parameters.AddWithValue("limit", limit);

        var hits = new List<SearchHit>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            hits.Add(new SearchHit(reader.GetString(0), reader.GetInt32(1),
                reader.IsDBNull(2) ? reader.GetInt32(1) : reader.GetInt32(2),
                reader.GetInt32(3), reader.GetString(4), reader.GetDouble(5))
                { DocumentId = documentId });
        }
        return hits;
    }

    public const string SearchSql = """
        SELECT d.OriginalName, c.PageNumber, c.EndPageNumber, c.ChunkIndex, c.ChunkText,
               c.Embedding <=> CAST(@vector AS vector) AS distance
        FROM DocumentChunks c
        JOIN Documents d ON d.DocumentId = c.DocumentId
        WHERE d.DocumentId = @id AND d.OwnerId = @owner AND d.Status = 'Ready' AND d.DeleteRequestedAt IS NULL
        ORDER BY distance, c.ChunkIndex
        LIMIT @limit
        """;
}
