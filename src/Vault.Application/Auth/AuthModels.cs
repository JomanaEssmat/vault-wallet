using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Vault.Domain.Users;

namespace Vault.Application.Auth;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(7);
}

/// <param name="RefreshToken">Null for web clients, which receive it as an HttpOnly cookie instead.</param>
public sealed record AuthTokensResponse(
    string AccessToken,
    string TokenType,
    int ExpiresIn,
    string? RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

public sealed record UserResponse(Guid Id, string Email, DateTimeOffset CreatedAt)
{
    public static UserResponse From(User user) => new(user.Id, user.Email, user.CreatedAt);
}

internal static class RefreshTokenCodec
{
    /// <summary>512 bits from a cryptographically secure generator: cannot be guessed.</summary>
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(64));

    /// <summary>
    /// Plain SHA-256 is enough here (unlike passwords): the input is already 512 random bits,
    /// so there is nothing to brute-force, and lookups must be fast.
    /// </summary>
    public static string Hash(string token) =>
        Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
