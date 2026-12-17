using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Vault.Application.Auth;

namespace Vault.IntegrationTests;

internal sealed record TestUser(HttpClient Client, string Email);

/// <summary>Shared helpers so each test reads as the scenario it checks.</summary>
internal static class TestApi
{
    public const string Password = "correct horse battery staple";

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    public static async Task RegisterAsync(this HttpClient client, string email, string password = Password)
    {
        var response = await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password }, Ct);
        response.EnsureSuccessStatusCode();
    }

    public static Task<HttpResponseMessage> LoginAsync(this HttpClient client, string email, string password = Password) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { email, password }, Ct);

    public static async Task<AuthTokensResponse> RegisterAndLoginAsync(this HttpClient client, string? email = null)
    {
        email ??= NewEmail();
        await client.RegisterAsync(email);
        var response = await client.LoginAsync(email);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthTokensResponse>(Ct))!;
    }

    /// <summary>A client logged in as a brand-new user.</summary>
    public static async Task<HttpClient> CreateUserClientAsync(this WebApplicationFactory<Program> factory) =>
        (await factory.CreateUserAsync()).Client;

    public static async Task<TestUser> CreateUserAsync(this WebApplicationFactory<Program> factory)
    {
        var email = NewEmail();
        var client = factory.CreateClient();
        var tokens = await client.RegisterAndLoginAsync(email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return new TestUser(client, email);
    }

    /// <summary>Opens a wallet and optionally funds it.</summary>
    public static async Task<Guid> OpenWalletAsync(this HttpClient client, string currency = "USD", decimal initialDeposit = 0m)
    {
        var response = await client.PostAsJsonAsync("/api/v1/wallets", new { currency }, Ct);
        response.EnsureSuccessStatusCode();
        var walletId = (await response.Content.ReadFromJsonAsync<Vault.Application.Wallets.WalletResponse>(Ct))!.Id;
        if (initialDeposit > 0)
        {
            (await client.DepositAsync(walletId, initialDeposit)).EnsureSuccessStatusCode();
        }

        return walletId;
    }

    public static Task<HttpResponseMessage> TransferAsync(
        this HttpClient client, Guid fromWalletId, string toEmail, decimal amount, string? note = null, string? idempotencyKey = null) =>
        client.PostMoneyAsync("/api/v1/transfers", new { fromWalletId, toEmail, amount, note }, idempotencyKey);

    public static async Task<decimal> BalanceAsync(this HttpClient client, Guid walletId) =>
        (await client.GetFromJsonAsync<Vault.Application.Wallets.WalletResponse>($"/api/v1/wallets/{walletId}", Ct))!.Balance;

    /// <summary>POSTs to a money-moving endpoint with an Idempotency-Key (a fresh one unless given).</summary>
    public static async Task<HttpResponseMessage> PostMoneyAsync(this HttpClient client, string url, object body, string? idempotencyKey = null)
    {
        var content = body is string json
            ? new StringContent(json, System.Text.Encoding.UTF8, "application/json")
            : (HttpContent)JsonContent.Create(body);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        request.Headers.Add("Idempotency-Key", idempotencyKey ?? Guid.NewGuid().ToString());
        return await client.SendAsync(request, Ct); // await: the request must outlive the send
    }

    public static Task<HttpResponseMessage> DepositAsync(this HttpClient client, Guid walletId, decimal amount, string? idempotencyKey = null) =>
        client.PostMoneyAsync($"/api/v1/wallets/{walletId}/deposits", new { amount }, idempotencyKey);

    public static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    public static async Task<string?> ProblemCodeAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var problem = await AssertProblemAsync(response, expected);
        return problem.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}
