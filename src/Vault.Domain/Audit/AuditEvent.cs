namespace Vault.Domain.Audit;

/// <summary>
/// An append-only record of a security-relevant action: who did what, when, and from where.
/// Written in the same transaction as the action itself, so the log can never disagree with the data.
/// </summary>
public sealed class AuditEvent
{
    public const int MaxUserAgentLength = 512;
    public const int MaxDetailsLength = 1000;

    private AuditEvent() { }

    public Guid Id { get; private set; }

    public string Action { get; private set; } = null!;

    /// <summary>Null when the actor is unknown, e.g. a failed login for an email that does not exist.</summary>
    public Guid? UserId { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public string? Details { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static AuditEvent Create(
        string action,
        Guid? userId,
        string? ipAddress,
        string? userAgent,
        string? details,
        DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            Action = action,
            UserId = userId,
            IpAddress = ipAddress,
            UserAgent = Truncate(userAgent, MaxUserAgentLength),
            Details = Truncate(details, MaxDetailsLength),
            OccurredAt = now,
        };

    // Attacker-controlled input (the User-Agent header) must not be able to bloat the table.
    private static string? Truncate(string? value, int max) =>
        value is { Length: > 0 } && value.Length > max ? value[..max] : value;
}

public static class AuditActions
{
    public const string UserRegistered = "user.registered";
    public const string LoginSucceeded = "auth.login_succeeded";
    public const string LoginFailed = "auth.login_failed";
    public const string LoginBlocked = "auth.login_blocked";
    public const string AccountLocked = "auth.account_locked";
    public const string TokenRefreshed = "auth.token_refreshed";
    public const string RefreshTokenReuseDetected = "auth.refresh_token_reuse_detected";
    public const string LoggedOut = "auth.logged_out";
    public const string WalletOpened = "wallet.opened";
    public const string WalletDeposit = "wallet.deposit";
    public const string TransferSent = "transfer.sent";
}
