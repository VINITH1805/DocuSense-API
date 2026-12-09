using Npgsql;
namespace DocuSense.Api.Services;

public sealed class UsageBudget(NpgsqlDataSource db)
{
    // One atomic counter per owner, operation and UTC date across API replicas.
    public static async Task<bool> ConsumeAsync(NpgsqlConnection conn, NpgsqlTransaction? tx,
        string owner, string operation, int limit, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO OwnerDailyUsage(OwnerId, Operation, UsageDay, Used)
            VALUES (@owner, @operation, (now() AT TIME ZONE 'UTC')::date, 1)
            ON CONFLICT (OwnerId, Operation, UsageDay) DO UPDATE
            SET Used = OwnerDailyUsage.Used + 1 WHERE OwnerDailyUsage.Used < @limit
            RETURNING Used
            """, conn, tx);
        cmd.Parameters.AddWithValue("owner", owner);
        cmd.Parameters.AddWithValue("operation", operation);
        cmd.Parameters.AddWithValue("limit", limit);
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    public async Task<bool> AllowQuestionAsync(string owner, CancellationToken ct)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await ConsumeAsync(conn, null, owner, "questions", 30, ct);
    }
}
