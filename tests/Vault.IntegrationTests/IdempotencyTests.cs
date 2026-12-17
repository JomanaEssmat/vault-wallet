using System.Net;
using System.Net.Http.Json;
using Vault.Application.Wallets;
using static Vault.IntegrationTests.TestApi;

namespace Vault.IntegrationTests;

/// <summary>"I clicked Pay, the screen froze, I clicked again." The money must move once.</summary>
public sealed class IdempotencyTests(VaultApiFactory factory)
{
    [Fact]
    public async Task Retrying_with_the_same_key_replays_the_result_without_moving_money_again()
    {
        var client = await factory.CreateUserClientAsync();
        var wallet = await client.OpenWalletAsync();
        var key = Guid.NewGuid().ToString();

        var first = await client.DepositAsync(wallet, 50m, key);
        var retry = await client.DepositAsync(wallet, 50m, key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("true", retry.Headers.GetValues("Idempotent-Replayed").Single());

        // The replay returns the original response (balance 50), and the wallet really holds 50.
        Assert.Equal(50m, (await retry.Content.ReadFromJsonAsync<WalletResponse>(Ct))!.Balance);
        Assert.Equal(50m, await client.BalanceAsync(wallet));
    }

    [Fact]
    public async Task Ten_simultaneous_retries_with_one_key_move_money_once()
    {
        var client = await factory.CreateUserClientAsync();
        var wallet = await client.OpenWalletAsync();
        var key = Guid.NewGuid().ToString();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.DepositAsync(wallet, 25m, key)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single(responses, r => !r.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(25m, await client.BalanceAsync(wallet));
    }

    [Fact]
    public async Task Reusing_a_key_for_a_different_request_is_rejected()
    {
        var client = await factory.CreateUserClientAsync();
        var wallet = await client.OpenWalletAsync();
        var key = Guid.NewGuid().ToString();
        (await client.DepositAsync(wallet, 10m, key)).EnsureSuccessStatusCode();

        var different = await client.DepositAsync(wallet, 99m, key);

        Assert.Equal("idempotency.key_reused", await ProblemCodeAsync(different, HttpStatusCode.UnprocessableEntity));
        Assert.Equal(10m, await client.BalanceAsync(wallet));
    }

    [Fact]
    public async Task Amounts_10_and_10_point_00_are_the_same_request()
    {
        var client = await factory.CreateUserClientAsync();
        var wallet = await client.OpenWalletAsync();
        var key = Guid.NewGuid().ToString();
        (await client.PostMoneyAsync($"/api/v1/wallets/{wallet}/deposits", """{ "amount": 10 }""", key)).EnsureSuccessStatusCode();

        var retry = await client.PostMoneyAsync($"/api/v1/wallets/{wallet}/deposits", """{ "amount": 10.00 }""", key);

        Assert.Equal("true", retry.Headers.GetValues("Idempotent-Replayed").Single());
    }

    [Fact]
    public async Task Money_endpoints_require_a_key()
    {
        var client = await factory.CreateUserClientAsync();
        var wallet = await client.OpenWalletAsync();

        var response = await client.PostAsJsonAsync($"/api/v1/wallets/{wallet}/deposits", new { amount = 10m }, Ct);

        Assert.Equal("idempotency.key_missing", await ProblemCodeAsync(response, HttpStatusCode.BadRequest));
        Assert.Equal(0m, await client.BalanceAsync(wallet));
    }

    [Fact]
    public async Task Keys_are_scoped_per_user()
    {
        var alice = await factory.CreateUserClientAsync();
        var bob = await factory.CreateUserClientAsync();
        var key = "same-key-" + Guid.NewGuid();

        var aliceDeposit = await alice.DepositAsync(await alice.OpenWalletAsync(), 10m, key);
        var bobDeposit = await bob.DepositAsync(await bob.OpenWalletAsync(), 10m, key);

        Assert.False(aliceDeposit.Headers.Contains("Idempotent-Replayed"));
        Assert.False(bobDeposit.Headers.Contains("Idempotent-Replayed"));
    }

    [Fact]
    public async Task A_failed_request_can_be_retried_with_the_same_key()
    {
        var alice = await factory.CreateUserAsync();
        var bob = await factory.CreateUserAsync();
        var aliceWallet = await alice.Client.OpenWalletAsync();
        await bob.Client.OpenWalletAsync();
        var key = Guid.NewGuid().ToString();

        var tooEarly = await alice.Client.TransferAsync(aliceWallet, bob.Email, 30m, idempotencyKey: key);
        Assert.Equal("wallet.insufficient_funds", await ProblemCodeAsync(tooEarly, HttpStatusCode.UnprocessableEntity));

        (await alice.Client.DepositAsync(aliceWallet, 30m)).EnsureSuccessStatusCode();
        var retry = await alice.Client.TransferAsync(aliceWallet, bob.Email, 30m, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(0m, await alice.Client.BalanceAsync(aliceWallet));
    }
}
