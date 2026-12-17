using System.Net;
using System.Net.Http.Json;
using System.Text;
using Vault.Application.Wallets;
using static Vault.IntegrationTests.TestApi;

namespace Vault.IntegrationTests;

public sealed class WalletEndpointsTests(VaultApiFactory factory)
{
    [Fact]
    public async Task Open_then_get_and_list_returns_the_wallet()
    {
        var client = await factory.CreateUserClientAsync();

        var created = await client.PostAsJsonAsync("/api/v1/wallets", new { currency = "usd" }, Ct);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var wallet = await created.Content.ReadFromJsonAsync<WalletResponse>(Ct);
        Assert.NotNull(wallet);
        Assert.Equal("USD", wallet.Currency);
        Assert.Equal(0m, wallet.Balance);

        var fetched = await client.GetFromJsonAsync<WalletResponse>(created.Headers.Location, Ct);
        Assert.Equal(wallet.Id, fetched!.Id);

        var mine = await client.GetFromJsonAsync<List<WalletResponse>>("/api/v1/wallets", Ct);
        Assert.Equal([wallet.Id], mine!.Select(w => w.Id));
    }

    [Fact]
    public async Task Second_wallet_in_same_currency_returns_409()
    {
        var client = await factory.CreateUserClientAsync();
        await OpenWalletAsync(client, "EUR");

        var response = await client.PostAsJsonAsync("/api/v1/wallets", new { currency = "EUR" }, Ct);

        Assert.Equal("wallet.already_exists", await ProblemCodeAsync(response, HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Deposits_accumulate_balance()
    {
        var client = await factory.CreateUserClientAsync();
        var wallet = await OpenWalletAsync(client);

        (await client.DepositAsync(wallet.Id, 25.50m)).EnsureSuccessStatusCode();
        var response = await client.DepositAsync(wallet.Id, 10m);

        var updated = await response.Content.ReadFromJsonAsync<WalletResponse>(Ct);
        Assert.Equal(35.50m, updated!.Balance);
    }

    [Fact]
    public async Task Unknown_wallet_returns_404_problem_with_code_and_trace_id()
    {
        var client = await factory.CreateUserClientAsync();

        var response = await client.GetAsync($"/api/v1/wallets/{Guid.NewGuid()}", Ct);

        var problem = await AssertProblemAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("wallet.not_found", problem.GetProperty("code").GetString());
        Assert.Matches("^[0-9a-f]{32}$", problem.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task Unsupported_currency_returns_400_with_domain_code()
    {
        var client = await factory.CreateUserClientAsync();

        var response = await client.PostAsJsonAsync("/api/v1/wallets", new { currency = "XYZ" }, Ct);

        Assert.Equal("wallet.unsupported_currency", await ProblemCodeAsync(response, HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Missing_field_returns_400_validation_problem()
    {
        var client = await factory.CreateUserClientAsync();

        var response = await client.PostAsJsonAsync("/api/v1/wallets", new { }, Ct);

        var problem = await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.TryGetProperty("errors", out _), "Expected a field-level 'errors' object.");
    }

    [Theory]
    [InlineData("0", "wallet.amount_not_positive")]
    [InlineData("10.001", "wallet.amount_too_precise")]
    [InlineData("5000000", "wallet.amount_too_large")]
    public async Task Invalid_deposit_returns_400_and_does_not_change_balance(string amount, string expectedCode)
    {
        var client = await factory.CreateUserClientAsync();
        var wallet = await OpenWalletAsync(client);

        var response = await client.PostMoneyAsync($"/api/v1/wallets/{wallet.Id}/deposits", $$"""{ "amount": {{amount}} }""");

        Assert.Equal(expectedCode, await ProblemCodeAsync(response, HttpStatusCode.BadRequest));
        var unchanged = await client.GetFromJsonAsync<WalletResponse>($"/api/v1/wallets/{wallet.Id}", Ct);
        Assert.Equal(0m, unchanged!.Balance);
    }

    [Fact]
    public async Task Malformed_json_returns_400_without_leaking_internals()
    {
        var client = await factory.CreateUserClientAsync();

        var response = await PostJsonAsync(client, "/api/v1/wallets", """{ "currency": """);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_route_returns_404_problem_for_logged_in_users()
    {
        var client = await factory.CreateUserClientAsync();

        var response = await client.GetAsync("/api/v1/does-not-exist", Ct);

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Health_endpoints_are_public_and_healthy()
    {
        var anonymous = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/live", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health/ready", Ct)).StatusCode);
    }

    private static async Task<WalletResponse> OpenWalletAsync(HttpClient client, string currency = "USD")
    {
        var response = await client.PostAsJsonAsync("/api/v1/wallets", new { currency }, Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WalletResponse>(Ct))!;
    }

    private static Task<HttpResponseMessage> PostJsonAsync(HttpClient client, string url, string json) =>
        client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"), Ct);
}
