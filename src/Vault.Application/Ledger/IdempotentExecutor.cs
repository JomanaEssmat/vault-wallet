using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vault.Application.Abstractions;
using Vault.Domain.Common;
using Vault.Domain.Ledger;

namespace Vault.Application.Ledger;

/// <summary>A result, plus whether it was replayed from an earlier request with the same key.</summary>
public sealed record Idempotent<T>(T Value, bool Replayed);

/// <summary>
/// Runs a money-moving operation exactly once per Idempotency-Key, in a single database transaction:
///
///   1. Claim the key (INSERT ... ON CONFLICT DO NOTHING).
///   2. Run the operation: lock wallets, move money, stage ledger rows.
///   3. Store the response on the key record.
///   4. SaveChanges + COMMIT: key, money and ledger become visible together, or not at all.
///
/// A retry with the same key finds the stored response and returns it without moving money.
/// A retry that arrives while the first is still running waits on the key row, then replays.
/// Failed operations are rolled back with their key, so the client may retry them.
/// </summary>
public sealed class IdempotentExecutor(IVaultDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<Result<Idempotent<T>>> ExecuteAsync<T>(
        Guid userId,
        string? key,
        string requestHash,
        Func<Task<Result<T>>> operation,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key))
        {
            return IdempotencyErrors.KeyMissing;
        }

        if (!IdempotencyRecord.IsValidKey(key))
        {
            return IdempotencyErrors.KeyInvalid;
        }

        await using var transaction = await db.BeginTransactionAsync(cancellationToken);
        var record = IdempotencyRecord.Start(userId, key, requestHash, clock.GetUtcNow());

        if (!await db.TryClaimIdempotencyKeyAsync(record, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return await ReplayAsync<T>(userId, key, requestHash, cancellationToken);
        }

        db.IdempotencyRecords.Attach(record); // inserted by raw SQL above; track it so Complete() is saved

        var result = await operation();
        if (!result.IsSuccess)
        {
            await transaction.RollbackAsync(cancellationToken);
            return result.Error;
        }

        record.Complete(JsonSerializer.Serialize(result.Value, Json), clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Idempotent<T>(result.Value, Replayed: false);
    }

    private async Task<Result<Idempotent<T>>> ReplayAsync<T>(Guid userId, string key, string requestHash, CancellationToken cancellationToken)
    {
        var existing = await db.IdempotencyRecords
            .AsNoTracking()
            .FirstAsync(r => r.UserId == userId && r.Key == key, cancellationToken);

        if (existing.RequestHash != requestHash)
        {
            return IdempotencyErrors.KeyReused;
        }

        var value = JsonSerializer.Deserialize<T>(existing.ResponseJson!, Json)!;
        return new Idempotent<T>(value, Replayed: true);
    }

    /// <summary>Fingerprint of what a request asks for. Amounts are normalized so 10 and 10.00 match.</summary>
    public static string HashRequest(string operation, params object?[] parts)
    {
        var text = string.Join('|', parts.Prepend(operation).Select(part => part switch
        {
            decimal amount => amount.ToString("0.############", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => part?.ToString() ?? string.Empty,
        }));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
