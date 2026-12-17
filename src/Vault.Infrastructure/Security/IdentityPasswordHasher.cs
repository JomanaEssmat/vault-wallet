using Microsoft.AspNetCore.Identity;
using Vault.Application.Abstractions;
using Vault.Domain.Users;

namespace Vault.Infrastructure.Security;

/// <summary>
/// Wraps ASP.NET Core Identity's hasher: PBKDF2 with HMAC-SHA512, a random salt per password and a
/// high iteration count, in a versioned format. Never write your own password hashing.
/// </summary>
internal sealed class IdentityPasswordHasher : IPasswordHasher
{
    private readonly PasswordHasher<User> _hasher = new();

    // Identity's hasher accepts a user for custom implementations; the default one ignores it.
    public string Hash(string password) => _hasher.HashPassword(null!, password);

    public PasswordCheck Verify(string passwordHash, string password) =>
        _hasher.VerifyHashedPassword(null!, passwordHash, password) switch
        {
            PasswordVerificationResult.Success => PasswordCheck.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordCheck.SuccessRehashNeeded,
            _ => PasswordCheck.Failed,
        };
}
