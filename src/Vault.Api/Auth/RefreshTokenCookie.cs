namespace Vault.Api.Auth;

/// <summary>
/// "Web mode" for browser clients. The refresh token travels in an HttpOnly cookie that
/// JavaScript cannot read, so an XSS bug cannot steal the session. Mobile and server clients
/// keep receiving it in the response body.
///
/// A client opts in with the <c>X-Vault-Client: web</c> header. Browsers will not attach a
/// custom header to a cross-site form post, so this also works as CSRF protection on top of SameSite=Strict.
/// </summary>
internal static class RefreshTokenCookie
{
    public const string Name = "vault_refresh";
    public const string ClientHeader = "X-Vault-Client";
    public const string WebClient = "web";

    // Only sent to the auth endpoints, never with ordinary API calls.
    private const string CookiePath = "/api/v1/auth";

    public static bool IsWebClient(HttpRequest request) =>
        string.Equals(request.Headers[ClientHeader], WebClient, StringComparison.Ordinal);

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public static void Write(HttpContext http, string token, DateTimeOffset expiresAt) =>
        http.Response.Cookies.Append(Name, token, Options(http, expiresAt));

    public static void Clear(HttpContext http) =>
        http.Response.Cookies.Delete(Name, Options(http, expiresAt: null));

    private static CookieOptions Options(HttpContext http, DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Path = CookiePath,
        Expires = expiresAt,
        IsEssential = true,

        // Always Secure, except local development over plain http://localhost.
        Secure = http.Request.IsHttps || !http.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment(),
    };
}
