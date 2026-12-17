using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vault.Application.Abstractions;
using Vault.Application.Audit;
using Vault.Domain.Audit;
using Vault.Domain.Common;
using Vault.Domain.Users;

namespace Vault.Application.Auth;

public sealed class AuthService(
    IVaultDbContext db,
    IPasswordHasher passwords,
    IAccessTokenIssuer accessTokens,
    AuditTrail audit,
    IOptions<AuthOptions> options,
    TimeProvider clock)
{
    // Hash of a random password. Verifying against it when the email is unknown makes that path
    // take as long as a real check, so response timing cannot reveal which emails are registered.
    private static string? s_dummyHash;

    public async Task<Result<UserResponse>> RegisterAsync(string? email, string? password, CancellationToken cancellationToken)
    {
        if (!Emails.TryNormalize(email, out var normalizedEmail))
        {
            return UserErrors.InvalidEmail;
        }

        if (PasswordPolicy.Validate(password) is { } passwordError)
        {
            return passwordError;
        }

        // Fast path for a friendly error. The unique index is the real guarantee under concurrency.
        if (await db.Users.AnyAsync(u => u.Email == normalizedEmail, cancellationToken))
        {
            return UserErrors.EmailTaken;
        }

        var user = User.Register(normalizedEmail, passwords.Hash(password!), clock.GetUtcNow());
        db.Users.Add(user);
        audit.Record(AuditActions.UserRegistered, user.Id);
        await db.SaveChangesAsync(cancellationToken);
        return UserResponse.From(user);
    }

    public async Task<Result<AuthTokensResponse>> LoginAsync(string? email, string? password, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        password ??= string.Empty;

        var user = Emails.TryNormalize(email, out var normalizedEmail)
            ? await db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail, cancellationToken)
            : null;

        if (user is null)
        {
            passwords.Verify(s_dummyHash ??= passwords.Hash(Guid.NewGuid().ToString()), password);
            audit.Record(AuditActions.LoginFailed, userId: null, details: "unknown email");
            await db.SaveChangesAsync(cancellationToken);
            return UserErrors.InvalidCredentials;
        }

        if (user.IsLockedOut(now))
        {
            audit.Record(AuditActions.LoginBlocked, user.Id, "account is locked");
            await db.SaveChangesAsync(cancellationToken);
            return UserErrors.InvalidCredentials;
        }

        var check = passwords.Verify(user.PasswordHash, password);
        if (check == PasswordCheck.Failed)
        {
            audit.Record(AuditActions.LoginFailed, user.Id, "wrong password");
            if (user.RecordFailedLogin(now))
            {
                audit.Record(AuditActions.AccountLocked, user.Id, $"locked until {user.LockedUntil:O}");
            }

            await db.SaveChangesAsync(cancellationToken);
            return UserErrors.InvalidCredentials;
        }

        if (check == PasswordCheck.SuccessRehashNeeded)
        {
            user.ReplacePasswordHash(passwords.Hash(password));
        }

        user.RecordSuccessfulLogin();
        var tokens = IssueTokens(user, familyId: Guid.CreateVersion7(now), now);
        audit.Record(AuditActions.LoginSucceeded, user.Id);
        await db.SaveChangesAsync(cancellationToken);
        return tokens;
    }

    public async Task<Result<AuthTokensResponse>> RefreshAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        var token = await FindRefreshTokenAsync(refreshToken, cancellationToken);
        if (token is null)
        {
            return UserErrors.InvalidRefreshToken;
        }

        var now = clock.GetUtcNow();
        if (token.IsRevoked)
        {
            // A token that was already rotated has been presented again. Either an attacker stole it,
            // or the real user is replaying it after an attacker used it first. We cannot tell which,
            // so we end the whole session: every token in the family dies, and the user logs in again.
            await RevokeFamilyAsync(token.FamilyId, now, cancellationToken);
            audit.Record(AuditActions.RefreshTokenReuseDetected, token.UserId, $"session {token.FamilyId} revoked");
            await db.SaveChangesAsync(cancellationToken);
            return UserErrors.InvalidRefreshToken;
        }

        if (!token.IsActive(now))
        {
            return UserErrors.InvalidRefreshToken;
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == token.UserId, cancellationToken);
        if (user is null || user.IsLockedOut(now))
        {
            return UserErrors.InvalidRefreshToken;
        }

        var tokens = IssueTokens(user, token.FamilyId, now, replacing: token);
        audit.Record(AuditActions.TokenRefreshed, user.Id);
        await db.SaveChangesAsync(cancellationToken);
        return tokens;
    }

    /// <summary>Ends the session the refresh token belongs to. Always succeeds, so it leaks nothing.</summary>
    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        var token = await FindRefreshTokenAsync(refreshToken, cancellationToken);
        if (token is null)
        {
            return;
        }

        await RevokeFamilyAsync(token.FamilyId, clock.GetUtcNow(), cancellationToken);
        audit.Record(AuditActions.LoggedOut, token.UserId);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result<UserResponse>> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        return user is null ? UserErrors.SessionInvalid : UserResponse.From(user);
    }

    private AuthTokensResponse IssueTokens(User user, Guid familyId, DateTimeOffset now, RefreshToken? replacing = null)
    {
        var rawRefreshToken = RefreshTokenCodec.Generate();
        var refreshToken = RefreshToken.Issue(
            user.Id,
            familyId,
            RefreshTokenCodec.Hash(rawRefreshToken),
            now,
            options.Value.RefreshTokenLifetime);

        db.RefreshTokens.Add(refreshToken);
        replacing?.Revoke(now, replacedByTokenId: refreshToken.Id);

        var accessToken = accessTokens.Issue(user, now);
        return new AuthTokensResponse(
            accessToken.Value,
            TokenType: "Bearer",
            ExpiresIn: (int)(accessToken.ExpiresAt - now).TotalSeconds,
            rawRefreshToken,
            refreshToken.ExpiresAt);
    }

    private async Task<RefreshToken?> FindRefreshTokenAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        var hash = RefreshTokenCodec.Hash(refreshToken);
        return await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
    }

    private async Task RevokeFamilyAsync(Guid familyId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var active = await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ToListAsync(cancellationToken);

        foreach (var token in active)
        {
            token.Revoke(now);
        }
    }
}
