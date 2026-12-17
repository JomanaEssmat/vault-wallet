using Vault.Domain.Users;

namespace Vault.UnitTests.Users;

public sealed class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Account_locks_on_the_fifth_failed_attempt_and_unlocks_after_the_duration()
    {
        var user = User.Register("a@example.com", "hash", Now);

        for (var attempt = 1; attempt < User.MaxFailedLoginAttempts; attempt++)
        {
            Assert.False(user.RecordFailedLogin(Now));
            Assert.False(user.IsLockedOut(Now));
        }

        Assert.True(user.RecordFailedLogin(Now));
        Assert.True(user.IsLockedOut(Now));
        Assert.True(user.IsLockedOut(Now + User.LockoutDuration - TimeSpan.FromSeconds(1)));
        Assert.False(user.IsLockedOut(Now + User.LockoutDuration));
    }

    [Fact]
    public void Successful_login_resets_the_failure_counter()
    {
        var user = User.Register("a@example.com", "hash", Now);
        user.RecordFailedLogin(Now);
        user.RecordFailedLogin(Now);

        user.RecordSuccessfulLogin();

        Assert.Equal(0, user.FailedLoginAttempts);
        Assert.Null(user.LockedUntil);
    }

    [Theory]
    [InlineData("  Alice@Example.COM ", "alice@example.com")]
    [InlineData("bob@example.com", "bob@example.com")]
    public void Valid_emails_are_normalized(string raw, string expected)
    {
        Assert.True(Emails.TryNormalize(raw, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-an-email")]
    [InlineData("Alice <alice@example.com>")]
    public void Invalid_emails_are_rejected(string? raw) =>
        Assert.False(Emails.TryNormalize(raw, out _));

    [Theory]
    [InlineData(null, "auth.password_too_short")]
    [InlineData("short", "auth.password_too_short")]
    [InlineData("elevenchars", "auth.password_too_short")]
    public void Weak_passwords_are_rejected(string? password, string expectedCode) =>
        Assert.Equal(expectedCode, PasswordPolicy.Validate(password)?.Code);

    [Fact]
    public void Password_length_boundaries()
    {
        Assert.Null(PasswordPolicy.Validate(new string('x', PasswordPolicy.MinLength)));
        Assert.Null(PasswordPolicy.Validate(new string('x', PasswordPolicy.MaxLength)));
        Assert.Equal("auth.password_too_long", PasswordPolicy.Validate(new string('x', PasswordPolicy.MaxLength + 1))?.Code);
    }

    [Fact]
    public void Refresh_token_is_inactive_once_revoked_or_expired()
    {
        var token = RefreshToken.Issue(Guid.NewGuid(), Guid.NewGuid(), "hash", Now, TimeSpan.FromDays(7));

        Assert.True(token.IsActive(Now));
        Assert.False(token.IsActive(Now + TimeSpan.FromDays(7)));

        token.Revoke(Now);
        Assert.False(token.IsActive(Now));
    }
}
