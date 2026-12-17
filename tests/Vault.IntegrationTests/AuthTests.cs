using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vault.Application.Auth;
using Vault.Domain.Audit;
using Vault.Domain.Users;
using Vault.Infrastructure.Persistence;
using static Vault.IntegrationTests.TestApi;

namespace Vault.IntegrationTests;

public sealed class AuthTests(VaultApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Register_login_and_call_a_protected_endpoint()
    {
        var email = NewEmail();
        var tokens = await _client.RegisterAndLoginAsync(email);

        Assert.Equal("Bearer", tokens.TokenType);
        Assert.Equal(15 * 60, tokens.ExpiresIn);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var me = await (await _client.SendAsync(request, Ct)).Content.ReadFromJsonAsync<UserResponse>(Ct);
        Assert.Equal(email, me!.Email);
    }

    [Fact]
    public async Task Email_is_case_insensitive_and_unique()
    {
        var email = NewEmail();
        await _client.RegisterAsync(email);

        var duplicate = await _client.PostAsJsonAsync("/api/v1/auth/register", new { email = email.ToUpperInvariant(), password = Password }, Ct);

        Assert.Equal("auth.email_taken", await ProblemCodeAsync(duplicate, HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Weak_password_is_rejected()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register", new { email = NewEmail(), password = "password1" }, Ct);

        Assert.Equal("auth.password_too_short", await ProblemCodeAsync(response, HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_identical_responses()
    {
        var email = NewEmail();
        await _client.RegisterAsync(email);

        var wrongPassword = await _client.LoginAsync(email, "definitely the wrong password");
        var unknownEmail = await _client.LoginAsync(NewEmail());

        var a = await AssertProblemAsync(wrongPassword, HttpStatusCode.Unauthorized);
        var b = await AssertProblemAsync(unknownEmail, HttpStatusCode.Unauthorized);
        Assert.Equal(a.GetProperty("code").GetString(), b.GetProperty("code").GetString());
        Assert.Equal(a.GetProperty("detail").GetString(), b.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Account_locks_after_five_failures_even_for_the_right_password()
    {
        var email = NewEmail();
        await _client.RegisterAsync(email);

        for (var i = 0; i < User.MaxFailedLoginAttempts; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _client.LoginAsync(email, "wrong password, attempt " + i)).StatusCode);
        }

        var correctPassword = await _client.LoginAsync(email);

        Assert.Equal("auth.invalid_credentials", await ProblemCodeAsync(correctPassword, HttpStatusCode.Unauthorized));
        Assert.Contains(AuditActions.AccountLocked, await AuditActionsForAsync(email));
        Assert.Contains(AuditActions.LoginBlocked, await AuditActionsForAsync(email));
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_old_one_stops_working()
    {
        var first = await _client.RegisterAndLoginAsync();

        var second = await RefreshAsync(first.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var rotated = await second.Content.ReadFromJsonAsync<AuthTokensResponse>(Ct);
        Assert.NotEqual(first.RefreshToken, rotated!.RefreshToken);

        var replay = await RefreshAsync(first.RefreshToken);
        Assert.Equal("auth.invalid_refresh_token", await ProblemCodeAsync(replay, HttpStatusCode.Unauthorized));
    }

    [Fact]
    public async Task Reusing_a_rotated_refresh_token_revokes_the_whole_session()
    {
        var email = NewEmail();
        var stolen = await _client.RegisterAndLoginAsync(email);

        // The attacker uses the stolen token first and gets a fresh pair...
        var attackerTokens = await (await RefreshAsync(stolen.RefreshToken)).Content.ReadFromJsonAsync<AuthTokensResponse>(Ct);

        // ...then the real user's app tries the same (now rotated) token: reuse is detected.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(stolen.RefreshToken)).StatusCode);

        // The attacker's token died with the session.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(attackerTokens!.RefreshToken)).StatusCode);
        Assert.Contains(AuditActions.RefreshTokenReuseDetected, await AuditActionsForAsync(email));
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var tokens = await _client.RegisterAndLoginAsync();

        var logout = await _client.PostAsJsonAsync("/api/v1/auth/logout", new { refreshToken = tokens.RefreshToken }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(tokens.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_tokens_are_stored_hashed_never_in_plain_text()
    {
        var tokens = await _client.RegisterAndLoginAsync();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
        Assert.False(await db.RefreshTokens.AnyAsync(t => t.TokenHash == tokens.RefreshToken, Ct));
    }

    private Task<HttpResponseMessage> RefreshAsync(string? refreshToken) =>
        _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken }, Ct);

    private async Task<List<string>> AuditActionsForAsync(string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(Ct);
        return await db.AuditEvents.Where(e => e.UserId == userId).Select(e => e.Action).ToListAsync(Ct);
    }
}
