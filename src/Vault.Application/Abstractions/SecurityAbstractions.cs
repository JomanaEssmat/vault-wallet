using Vault.Domain.Users;

namespace Vault.Application.Abstractions;

public enum PasswordCheck
{
    Failed,
    Success,

    /// <summary>Correct password, but hashed with outdated settings: re-hash it now that we have the plain text.</summary>
    SuccessRehashNeeded,
}

public interface IPasswordHasher
{
    string Hash(string password);

    PasswordCheck Verify(string passwordHash, string password);
}

public sealed record AccessToken(string Value, DateTimeOffset ExpiresAt);

public interface IAccessTokenIssuer
{
    AccessToken Issue(User user, DateTimeOffset now);
}

/// <summary>Who is calling, for the audit log. Implemented by the API from the HTTP request.</summary>
public interface IRequestContext
{
    string? IpAddress { get; }

    string? UserAgent { get; }
}
