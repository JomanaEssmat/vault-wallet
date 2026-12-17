namespace Vault.Domain.Users;

/// <summary>A registered user. Owns the brute-force lockout rules.</summary>
public sealed class User
{
    public const int MaxFailedLoginAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private User() { }

    public Guid Id { get; private set; }

    /// <summary>Always stored normalized (trimmed, lower-case), so lookups and the unique index agree.</summary>
    public string Email { get; private set; } = null!;

    /// <summary>A salted PBKDF2 hash. The plain password is never stored or logged.</summary>
    public string PasswordHash { get; private set; } = null!;

    public int FailedLoginAttempts { get; private set; }

    public DateTimeOffset? LockedUntil { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static User Register(string normalizedEmail, string passwordHash, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        Email = normalizedEmail,
        PasswordHash = passwordHash,
        CreatedAt = now,
    };

    public bool IsLockedOut(DateTimeOffset now) => LockedUntil > now;

    /// <returns><c>true</c> if this failure locked the account.</returns>
    public bool RecordFailedLogin(DateTimeOffset now)
    {
        FailedLoginAttempts++;
        if (FailedLoginAttempts < MaxFailedLoginAttempts)
        {
            return false;
        }

        FailedLoginAttempts = 0;
        LockedUntil = now + LockoutDuration;
        return true;
    }

    public void RecordSuccessfulLogin()
    {
        FailedLoginAttempts = 0;
        LockedUntil = null;
    }

    /// <summary>Used when the hashing algorithm's settings are upgraded and an old hash is re-hashed on login.</summary>
    public void ReplacePasswordHash(string passwordHash) => PasswordHash = passwordHash;
}
