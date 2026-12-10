using DocuSense.Api.Auth;
using DocuSense.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace DocuSense.Api.Controllers;

[Authorize]
[Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("expensive")]
[ApiController]
[Route("api/documents/upload")]
public sealed class DocumentUploadController(
    NpgsqlDataSource db, PrivatePdfStorage storage, IHostEnvironment env, IConfiguration config, ILogger<DocumentUploadController> log) : ControllerBase
{
    private const int MaxPdfBytes = 5_000_000;
    // Allow ordinary multipart headers in addition to a file at the exact limit.
    private const int MaxRequestBytes = MaxPdfBytes + 64 * 1024;

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<IActionResult> Upload(CancellationToken ct)
    {
        if (!Request.HasFormContentType)
            return StatusCode(415, "Use multipart/form-data.");
        IFormCollection form;
        try
        {
            form = await Request.ReadFormAsync(ct);
        }
        catch (InvalidDataException)
        {
            return BadRequest("Invalid multipart form.");
        }
        catch (BadHttpRequestException ex)
        {
            return StatusCode(ex.StatusCode, "Invalid upload request.");
        }
        if (form.Count != 0 || form.Files.Count != 1 || form.Files[0].Name != "file")
            return BadRequest("Send exactly one file in the file field.");

        var file = form.Files[0];
        if (file.Length == 0)
            return BadRequest("The PDF is empty.");
        if (file.Length > MaxPdfBytes)
            return StatusCode(413, "The PDF exceeds 5,000,000 bytes.");

        var name = Path.GetFileName(file.FileName.Replace('\\', '/')).Trim();
        if (name.Length is 0 or > 255 || name.Any(char.IsControl))
            return BadRequest("Choose a filename of 1 to 255 characters.");
        if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(file.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase))
            return StatusCode(415, "Choose a PDF with content type application/pdf.");

        var header = new byte[5];
        if (file.Length < header.Length)
            return BadRequest("Missing PDF signature.");
        // Reopen the buffered form file below so storage receives the full original.
        await using (var probe = file.OpenReadStream())
            await probe.ReadExactlyAsync(header.AsMemory(), ct);
        if (!header.AsSpan().SequenceEqual("%PDF-"u8))
            return BadRequest("Missing PDF signature.");

        string digest;
        await using (var original = file.OpenReadStream())
        {
            var hash = await System.Security.Cryptography.SHA256.HashDataAsync(original, ct);
            digest = Convert.ToHexString(hash);
        }

        var requireApprovedPdf = config.GetValue<bool>(
            "Demo:RequireApprovedPdf",
            defaultValue: !env.IsDevelopment());

        if (requireApprovedPdf)
        {
            var approvedHashes = config.GetSection("Demo:ApprovedPdfSha256")
                .Get<string[]>() ?? [];

            if (!approvedHashes.Contains(digest, StringComparer.OrdinalIgnoreCase))
            {
                return BadRequest("Public demo uploads must use an approved sample PDF.");
            }
        }

        var id = Guid.NewGuid();
        var key = $"{id:D}/original.pdf";
        var owner = User.OwnerId();
        try
        {
            await using (var conn = await db.OpenConnectionAsync(ct))
            await using (var tx = await conn.BeginTransactionAsync(ct))
            {
                await using var guard = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@owner, 0))", conn, tx);
                guard.Parameters.AddWithValue("owner", owner);
                await guard.ExecuteNonQueryAsync(ct);
                await using var total = new NpgsqlCommand("SELECT COALESCE(sum(SizeBytes), 0)::bigint FROM Documents WHERE OwnerId = @owner", conn, tx);
                total.Parameters.AddWithValue("owner", owner);
                if ((long)(await total.ExecuteScalarAsync(ct))! + file.Length > 25000000 ||
                    !await UsageBudget.ConsumeAsync(conn, tx, owner, "uploads", 5, ct))
                    return StatusCode(429, "Upload allowance reached (5 per UTC day or 25 MB stored).");

                await using var insert = new NpgsqlCommand("""
                INSERT INTO Documents(DocumentId, OwnerId, OriginalName, StorageKey, SizeBytes, UploadSha256, Status)
                VALUES (@id, @owner, @name, @key, @bytes, @digest, 'Uploading')
                """, conn, tx);
                insert.Parameters.AddWithValue("id", id);
                insert.Parameters.AddWithValue("owner", owner);
                insert.Parameters.AddWithValue("name", name);
                insert.Parameters.AddWithValue("key", key);
                insert.Parameters.AddWithValue("bytes", file.Length);
                insert.Parameters.AddWithValue("digest", digest);
                await insert.ExecuteNonQueryAsync(ct);
                await tx.CommitAsync(ct);
            }

            await using var pdf = file.OpenReadStream();
            await storage.StoreAsync(key, pdf, file.Length, ct);
            // Once the object is confirmed, finish the short DB update even on client disconnect.
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var finish = db.CreateCommand("""
                UPDATE Documents SET Status = 'Processing'
                WHERE DocumentId = @id AND OwnerId = @owner AND Status = 'Uploading'
                """);
            finish.Parameters.AddWithValue("id", id);
            finish.Parameters.AddWithValue("owner", owner);
            if (await finish.ExecuteNonQueryAsync(deadline.Token) != 1)
                throw new InvalidOperationException("Could not confirm the upload row.");
        }
        catch (Exception ex) when (ex is NpgsqlException or HttpRequestException or OperationCanceledException or TimeoutException or InvalidOperationException)
        {
            // An ambiguous network result can leave a private object. Retain its tracked key for inspection.
            log.LogWarning("Upload {DocumentId} could not be confirmed. Error {ErrorType}, upstream HTTP {HttpStatus}.",
                id, ex.GetType().Name, (ex as HttpRequestException)?.StatusCode);
            return StatusCode(503, new { documentId = id, message = "Upload could not be confirmed." });
        }
        return Accepted(new { documentId = id, status = "Processing" });
    }
}
