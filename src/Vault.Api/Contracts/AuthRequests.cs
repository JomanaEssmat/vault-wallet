using System.ComponentModel.DataAnnotations;

namespace Vault.Api.Contracts;

// Max lengths are checked at the edge before any hashing or database work, so oversized
// input is rejected cheaply. Detailed rules (password policy, email format) live in the domain.

public sealed record RegisterRequest
{
    [Required]
    [StringLength(254)]
    public string? Email { get; init; }

    /// <summary>12 to 128 characters. Passphrases welcome.</summary>
    [Required]
    [StringLength(128)]
    public string? Password { get; init; }
}

public sealed record LoginRequest
{
    [Required]
    [StringLength(254)]
    public string? Email { get; init; }

    [Required]
    [StringLength(128)]
    public string? Password { get; init; }
}

/// <summary>Body for API/mobile clients. Web clients send no body: the token comes from the HttpOnly cookie.</summary>
public sealed record RefreshTokenRequest
{
    [StringLength(200)]
    public string? RefreshToken { get; init; }
}
