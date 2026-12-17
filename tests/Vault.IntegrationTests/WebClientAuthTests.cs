using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Vault.Application.Auth;
using static Vault.IntegrationTests.TestApi;

namespace Vault.IntegrationTests;

/// <summary>Browser clients: the refresh token lives in an HttpOnly cookie, never in JavaScript.</summary>
public sealed class WebClientAuthTests(VaultApiFactory factory)
{
    // https, because the cookie is Secure and a real cookie jar won't send it over plain http.
    private readonly HttpClient _browser = CreateBrowser(factory);

    [Fact]
    public async Task Login_sets_a_hardened_cookie_and_keeps_the_token_out_of_json()
    {
        var email = NewEmail();
        await _browser.RegisterAsync(email);

        var response = await _browser.LoginAsync(email);

        var tokens = await response.Content.ReadFromJsonAsync<AuthTokensResponse>(Ct);
        Assert.Null(tokens!.RefreshToken);
        Assert.False(string.IsNullOrEmpty(tokens.AccessToken));

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("vault_refresh=", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refresh_uses_the_cookie_and_logout_ends_the_session()
    {
        var email = NewEmail();
        await _browser.RegisterAsync(email);
        (await _browser.LoginAsync(email)).EnsureSuccessStatusCode();

        // No body: the browser sends the cookie automatically.
        var refreshed = await _browser.PostAsJsonAsync("/api/v1/auth/refresh", new { }, Ct);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.Null((await refreshed.Content.ReadFromJsonAsync<AuthTokensResponse>(Ct))!.RefreshToken);

        var logout = await _browser.PostAsJsonAsync("/api/v1/auth/logout", new { }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var afterLogout = await _browser.PostAsJsonAsync("/api/v1/auth/refresh", new { }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, afterLogout.StatusCode);
    }

    [Fact]
    public async Task Cookie_is_ignored_without_the_web_client_header()
    {
        var email = NewEmail();
        await _browser.RegisterAsync(email);
        (await _browser.LoginAsync(email)).EnsureSuccessStatusCode();

        // Same cookie jar, but no X-Vault-Client header: what a cross-site form post would look like.
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh") { Content = JsonContent.Create(new { }) };
        request.Headers.Remove("X-Vault-Client");
        _browser.DefaultRequestHeaders.Remove("X-Vault-Client");

        var response = await _browser.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static HttpClient CreateBrowser(VaultApiFactory factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = true,
        });
        client.DefaultRequestHeaders.Add("X-Vault-Client", "web");
        return client;
    }
}
