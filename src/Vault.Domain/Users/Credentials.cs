using System.Diagnostics.CodeAnalysis;
using System.Net.Mail;
using Vault.Domain.Common;

namespace Vault.Domain.Users;

public static class Emails
{
    public const int MaxLength = 254;

    public static bool TryNormalize(string? raw, [NotNullWhen(true)] out string? normalized)
    {
        normalized = null;
        var trimmed = raw?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLength)
        {
            return false;
        }

        // MailAddress also accepts "Name <a@b.c>": require the input to be the bare address.
        if (!MailAddress.TryCreate(trimmed, out var address) || address.Address != trimmed)
        {
            return false;
        }

        normalized = trimmed.ToLowerInvariant();
        return true;
    }
}

/// <summary>
/// NIST SP 800-63B guidance: length matters more than composition rules ("must contain a symbol").
/// The maximum stops attackers sending megabyte passwords to make hashing burn CPU.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 12;
    public const int MaxLength = 128;

    public static Error? Validate(string? password) => password switch
    {
        null => UserErrors.PasswordTooShort,
        { Length: < MinLength } => UserErrors.PasswordTooShort,
        { Length: > MaxLength } => UserErrors.PasswordTooLong,
        _ => null,
    };
}
