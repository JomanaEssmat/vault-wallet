using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Vault.Api.Auth;
using Vault.Api.Contracts;
using Vault.Api.ErrorHandling;
using Vault.Api.Security;
using Vault.Application.Auth;

namespace Vault.Api.Endpoints;

internal static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth")
            .WithTags("Auth")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiting.AuthPolicy);

        auth.MapPost("/register", Register)
            .WithSummary("Create an account")
            .ProducesValidationProblem();

        auth.MapPost("/login", Login)
            .WithSummary("Log in: returns a 15-minute access token and a rotating refresh token")
            .WithDescription("Send header 'X-Vault-Client: web' to receive the refresh token as an HttpOnly cookie instead of in the body.")
            .ProducesValidationProblem();

        auth.MapPost("/refresh", Refresh)
            .WithSummary("Swap a refresh token for new tokens. Each refresh token works once.")
            .WithDescription("Web clients send no body: the token is read from the HttpOnly cookie.")
            .ProducesValidationProblem();

        auth.MapPost("/logout", Logout)
            .WithSummary("End the session the refresh token belongs to");

        app.MapGet("/api/v1/me", Me)
            .WithTags("Auth")
            .WithSummary("The logged-in user");

        return app;
    }

    private static async Task<Results<Created<UserResponse>, ProblemHttpResult>> Register(
        RegisterRequest request, AuthService auth, CancellationToken cancellationToken)
    {
        var result = await auth.RegisterAsync(request.Email, request.Password, cancellationToken);
        return result.IsSuccess ? TypedResults.Created("/api/v1/me", result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<AuthTokensResponse>, ProblemHttpResult>> Login(
        LoginRequest request, HttpContext http, AuthService auth, CancellationToken cancellationToken)
    {
        var result = await auth.LoginAsync(request.Email, request.Password, cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(Deliver(http, result.Value)) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<AuthTokensResponse>, ProblemHttpResult>> Refresh(
        RefreshTokenRequest? request, HttpContext http, AuthService auth, CancellationToken cancellationToken)
    {
        var isWeb = RefreshTokenCookie.IsWebClient(http.Request);
        var token = isWeb ? RefreshTokenCookie.Read(http.Request) : request?.RefreshToken;

        var result = await auth.RefreshAsync(token, cancellationToken);
        if (result.IsSuccess)
        {
            return TypedResults.Ok(Deliver(http, result.Value));
        }

        if (isWeb)
        {
            RefreshTokenCookie.Clear(http);
        }

        return result.Error.ToProblem();
    }

    private static async Task<NoContent> Logout(
        RefreshTokenRequest? request, HttpContext http, AuthService auth, CancellationToken cancellationToken)
    {
        var isWeb = RefreshTokenCookie.IsWebClient(http.Request);
        var token = isWeb ? RefreshTokenCookie.Read(http.Request) : request?.RefreshToken;

        await auth.LogoutAsync(token, cancellationToken);
        if (isWeb)
        {
            RefreshTokenCookie.Clear(http);
        }

        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<UserResponse>, ProblemHttpResult>> Me(
        ClaimsPrincipal user, AuthService auth, CancellationToken cancellationToken)
    {
        var result = await auth.GetCurrentUserAsync(user.GetUserId(), cancellationToken);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    /// <summary>Web clients get the refresh token as an HttpOnly cookie and never see it in JSON.</summary>
    private static AuthTokensResponse Deliver(HttpContext http, AuthTokensResponse tokens)
    {
        if (!RefreshTokenCookie.IsWebClient(http.Request) || tokens.RefreshToken is null)
        {
            return tokens;
        }

        RefreshTokenCookie.Write(http, tokens.RefreshToken, tokens.RefreshTokenExpiresAt);
        return tokens with { RefreshToken = null };
    }
}
