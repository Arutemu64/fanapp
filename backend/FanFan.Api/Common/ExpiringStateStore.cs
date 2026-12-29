using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using Npgsql;

namespace FanFan.Api.Common;

/// <summary>
/// Durable PostgreSQL fixed-window rate limits and single-owner cooldowns using independent
/// commands so attempts persist even when the outer request fails or rolls back.
/// </summary>
public sealed class ExpiringStateStore(NpgsqlDataSource dataSource)
{
    public sealed class CooldownLease(ExpiringStateStore store, string key, string token)
    {
        public Task ReleaseAsync(CancellationToken cancellationToken = default) =>
            store.ReleaseCooldownAsync(key, token, cancellationToken);
    }

    public async Task HitRateLimitAsync(
        string key,
        int limit,
        int windowSeconds,
        string errorCode,
        CancellationToken cancellationToken
    )
    {
        await using var cmd = dataSource.CreateCommand(
            """
            INSERT INTO "RateLimits" AS r ("Key", "Hits", "ExpiresAt")
            VALUES (@key, 1, now() + make_interval(secs => @window))
            ON CONFLICT ("Key") DO UPDATE SET
                "Hits" = CASE WHEN r."ExpiresAt" <= now() THEN 1 ELSE r."Hits" + 1 END,
                "ExpiresAt" = CASE WHEN r."ExpiresAt" <= now() THEN EXCLUDED."ExpiresAt" ELSE r."ExpiresAt" END
            RETURNING "Hits", EXTRACT(EPOCH FROM ("ExpiresAt" - now()))::double precision
            """
        );
        cmd.Parameters.AddWithValue("key", key);
        cmd.Parameters.AddWithValue("window", windowSeconds);

        await using var reader = await cmd.ExecuteReaderAsync(
            CommandBehavior.SingleRow,
            cancellationToken
        );
        await reader.ReadAsync(cancellationToken);
        var hits = reader.GetInt32(0);
        var secondsLeft = reader.GetDouble(1);

        if (hits > limit)
        {
            var retryAfter = Math.Max(1, (int)Math.Ceiling(secondsLeft));
            throw new RateLimitedException(errorCode, retryAfter);
        }
    }

    public async Task<CooldownLease> ClaimCooldownAsync(
        string key,
        int seconds,
        string errorCode,
        CancellationToken cancellationToken
    )
    {
        var token = RandomNumberGenerator.GetHexString(32, lowercase: true);
        if (await TryClaimInternalAsync(key, token, seconds, cancellationToken))
        {
            return new CooldownLease(this, key, token);
        }

        var retryAfter = await GetCooldownRetryAfterAsync(key, cancellationToken);
        throw new RateLimitedException(errorCode, retryAfter);
    }

    public Task<bool> TryClaimOnceAsync(
        string key,
        int seconds,
        CancellationToken cancellationToken
    )
    {
        var token = RandomNumberGenerator.GetHexString(32, lowercase: true);
        return TryClaimInternalAsync(key, token, Math.Max(1, seconds), cancellationToken);
    }

    private async Task<bool> TryClaimInternalAsync(
        string key,
        string token,
        int seconds,
        CancellationToken cancellationToken
    )
    {
        await using var cmd = dataSource.CreateCommand(
            """
            INSERT INTO "Cooldowns" AS c ("Key", "Token", "ExpiresAt")
            VALUES (@key, @token, now() + make_interval(secs => @seconds))
            ON CONFLICT ("Key") DO UPDATE SET
                "Token" = EXCLUDED."Token",
                "ExpiresAt" = EXCLUDED."ExpiresAt"
            WHERE c."ExpiresAt" <= now()
            RETURNING c."Key"
            """
        );
        cmd.Parameters.AddWithValue("key", key);
        cmd.Parameters.AddWithValue("token", token);
        cmd.Parameters.AddWithValue("seconds", seconds);

        var claimed = await cmd.ExecuteScalarAsync(cancellationToken);
        return claimed is not null and not DBNull;
    }

    private async Task<int> GetCooldownRetryAfterAsync(
        string key,
        CancellationToken cancellationToken
    )
    {
        await using var cmd = dataSource.CreateCommand(
            """
            SELECT EXTRACT(EPOCH FROM ("ExpiresAt" - now()))::double precision
            FROM "Cooldowns"
            WHERE "Key" = @key
            """
        );
        cmd.Parameters.AddWithValue("key", key);

        var raw = await cmd.ExecuteScalarAsync(cancellationToken);
        var secondsLeft = raw is null or DBNull
            ? 0.0
            : Convert.ToDouble(raw, CultureInfo.InvariantCulture);
        return Math.Max(1, (int)Math.Ceiling(secondsLeft));
    }

    private async Task ReleaseCooldownAsync(
        string key,
        string token,
        CancellationToken cancellationToken
    )
    {
        await using var cmd = dataSource.CreateCommand(
            """DELETE FROM "Cooldowns" WHERE "Key" = @key AND "Token" = @token"""
        );
        cmd.Parameters.AddWithValue("key", key);
        cmd.Parameters.AddWithValue("token", token);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
