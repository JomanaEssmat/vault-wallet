using Vault.Domain.Common;

namespace Vault.Domain.Ledger;

/// <summary>
/// Remembers the result of a money-moving request by its client-chosen Idempotency-Key.
/// If the client retries (timeout, double click, flaky network), the stored result is returned
/// and the money does not move twice.
/// </summary>
public sealed class IdempotencyRecord
{
    public const int MaxKeyLength = 100;

    private IdempotencyRecord() { }

    public Guid UserId { get; private set; }

    public string Key { get; private set; } = null!;

    /// <summary>SHA-256 of what the request asked for. Same key + different request = client bug.</summary>
    public string RequestHash { get; private set; } = null!;

    public string? ResponseJson { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public static IdempotencyRecord Start(Guid userId, string key, string requestHash, DateTimeOffset now) => new()
    {
        UserId = userId,
        Key = key,
        RequestHash = requestHash,
        CreatedAt = now,
    };

    public void Complete(string responseJson, DateTimeOffset now)
    {
        ResponseJson = responseJson;
        CompletedAt = now;
    }

    /// <summary>Printable ASCII, 1 to 100 characters. A UUID is the usual choice.</summary>
    public static bool IsValidKey(string? key) =>
        key is { Length: > 0 and <= MaxKeyLength } && key.All(c => c is >= '!' and <= '~');
}

public static class IdempotencyErrors
{
    public static Error KeyMissing =>
        Error.Validation("idempotency.key_missing", "Send an Idempotency-Key header (for example a UUID) so a retried request can't move money twice.");

    public static Error KeyInvalid =>
        Error.Validation("idempotency.key_invalid", $"Idempotency-Key must be 1-{IdempotencyRecord.MaxKeyLength} printable ASCII characters.");

    public static Error KeyReused =>
        Error.BusinessRule("idempotency.key_reused", "This Idempotency-Key was already used for a different request.");
}
