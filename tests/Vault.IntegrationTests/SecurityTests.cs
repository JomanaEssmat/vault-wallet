using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Vault.Application.Wallets;
using static Vault.IntegrationTests.TestApi;

namespace Vault.IntegrationTests;

/// <summary>Attacks we expect the API to shut down.</summary>
public sealed class SecurityTests(VaultApiFactory factory)
{
    [Fact]
    public async Task Endpoints_are_closed_by_default_without_a_token()
    {
        var anonymous = factory.CreateClient();

        await AssertProblemAsync(await anonymous.GetAsync("/api/v1/wallets", Ct), HttpStatusCode.Unauthorized);
        await AssertProblemAsync(await anonymous.GetAsync("/api/v1/me", Ct), HttpStatusCode.Unauthorized);

        // Even routes that don't exist: anonymous callers can't map the API surface.
        await AssertProblemAsync(await anonymous.GetAsync("/api/v1/does-not-exist", Ct), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task User_cannot_read_or_deposit_into_someone_elses_wallet()
    {
        var alice = await factory.CreateUserClientAsync();
        var mallory = await factory.CreateUserClientAsync();
        var created = await alice.PostAsJsonAsync("/api/v1/wallets", new { currency = "USD" }, Ct);
        var aliceWallet = (await created.Content.ReadFromJsonAsync<WalletResponse>(Ct))!;

        var read = await mallory.GetAsync($"/api/v1/wallets/{aliceWallet.Id}", Ct);
        var deposit = await mallory.DepositAsync(aliceWallet.Id, 1m);
        var list = await mallory.GetFromJsonAsync<List<WalletResponse>>("/api/v1/wallets", Ct);

        // 404, not 403: Mallory can't even learn that the wallet exists.
        Assert.Equal("wallet.not_found", await ProblemCodeAsync(read, HttpStatusCode.NotFound));
        Assert.Equal("wallet.not_found", await ProblemCodeAsync(deposit, HttpStatusCode.NotFound));
        Assert.Empty(list!);
    }

    [Theory]
    [InlineData("not-a-jwt")]
    [InlineData("eyJhbGciOiJub25lIiwidHlwIjoiSldUIn0.eyJzdWIiOiIwMTlhMDAwMC0wMDAwLTcwMDAtODAwMC0wMDAwMDAwMDAwMDAifQ.")] // alg: none
    public async Task Forged_tokens_are_rejected(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        await AssertProblemAsync(await client.GetAsync("/api/v1/me", Ct), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Token_with_tampered_payload_is_rejected()
    {
        var client = factory.CreateClient();
        var tokens = await client.RegisterAndLoginAsync();
        var parts = tokens.AccessToken.Split('.');

        // Swap in another valid-looking payload but keep the original signature.
        var otherTokens = await client.RegisterAndLoginAsync();
        var forged = $"{parts[0]}.{otherTokens.AccessToken.Split('.')[1]}.{parts[2]}";
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forged);

        await AssertProblemAsync(await client.GetAsync("/api/v1/me", Ct), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Responses_carry_security_headers_and_no_server_banner()
    {
        var response = await factory.CreateClient().GetAsync("/api/v1/wallets", Ct); // even on a 401

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Auth_endpoints_are_rate_limited_with_retry_after()
    {
        await using var limited = factory.WithSettings(new Dictionary<string, string?>
        {
            ["RateLimiting:AuthPermitLimit"] = "3",
            ["RateLimiting:AuthWindowSeconds"] = "60",
        });
        var client = limited.CreateClient();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync(NewEmail(), "wrong password")).StatusCode);
        }

        var blocked = await client.LoginAsync(NewEmail(), "wrong password");

        Assert.Equal("rate_limited", await ProblemCodeAsync(blocked, HttpStatusCode.TooManyRequests));
        Assert.NotNull(blocked.Headers.RetryAfter);
    }
}
