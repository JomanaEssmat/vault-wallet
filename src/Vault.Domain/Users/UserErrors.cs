using Vault.Domain.Common;

namespace Vault.Domain.Users;

public static class UserErrors
{
    public static Error InvalidEmail =>
        Error.Validation("auth.invalid_email", "Email address is not valid.");

    public static Error PasswordTooShort =>
        Error.Validation("auth.password_too_short", $"Password must be at least {PasswordPolicy.MinLength} characters.");

    public static Error PasswordTooLong =>
        Error.Validation("auth.password_too_long", $"Password must be at most {PasswordPolicy.MaxLength} characters.");

    public static Error EmailTaken =>
        Error.Conflict("auth.email_taken", "An account with this email already exists.");

    /// <summary>
    /// Deliberately identical for "no such user", "wrong password" and "locked out",
    /// so the response never reveals which emails are registered.
    /// </summary>
    public static Error InvalidCredentials =>
        new("auth.invalid_credentials", "Invalid email or password, or the account is temporarily locked.", ErrorType.Unauthorized);

    public static Error InvalidRefreshToken =>
        new("auth.invalid_refresh_token", "The refresh token is invalid, expired or revoked. Please log in again.", ErrorType.Unauthorized);

    public static Error SessionInvalid =>
        new("auth.session_invalid", "Your session is no longer valid. Please log in again.", ErrorType.Unauthorized);
}
