using System.Net;
using System.Net.Http.Json;
using Vault.Application.Ledger;
using static Vault.IntegrationTests.TestApi;

namespace Vault.IntegrationTests;

public sealed class TransferTests(VaultApiFactory factory)
{
    [Fact]
    public async Task Transfer_moves_money_and_both_statements_show_it()
    {
        var alice = await factory.CreateUserAsync();
        var bob = await factory.CreateUserAsync();
        var aliceWallet = await alice.Client.OpenWalletAsync(initialDeposit: 100m);
        var bobWallet = await bob.Client.OpenWalletAsync();

        var response = await alice.Client.TransferAsync(aliceWallet, bob.Email.ToUpperInvariant(), 35.50m, note: "Dinner");

        var transfer = await response.Content.ReadFromJsonAsync<TransferResponse>(Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(64.50m, transfer!.BalanceAfter);
        Assert.Equal(bob.Email, transfer.RecipientEmail);
        Assert.Equal(35.50m, await bob.Client.BalanceAsync(bobWallet));

        var aliceHistory = await HistoryAsync(alice.Client, aliceWallet);
        var sent = aliceHistory[0];
        Assert.Equal("transfer_out", sent.Type);
        Assert.Equal(-35.50m, sent.Amount);
        Assert.Equal(64.50m, sent.BalanceAfter);
        Assert.Equal(bob.Email, sent.Counterparty);
        Assert.Equal("Dinner", sent.Note);
        Assert.Equal("deposit", aliceHistory[1].Type);

        var received = Assert.Single(await HistoryAsync(bob.Client, bobWallet));
        Assert.Equal("transfer_in", received.Type);
        Assert.Equal(35.50m, received.Amount);
        Assert.Equal(alice.Email, received.Counterparty);
        Assert.Equal(sent.TransactionId, received.TransactionId); // two sides of one transaction
    }

    [Fact]
    public async Task Insufficient_funds_returns_422_and_moves_nothing()
    {
        var alice = await factory.CreateUserAsync();
        var bob = await factory.CreateUserAsync();
        var aliceWallet = await alice.Client.OpenWalletAsync(initialDeposit: 10m);
        var bobWallet = await bob.Client.OpenWalletAsync();

        var response = await alice.Client.TransferAsync(aliceWallet, bob.Email, 10.01m);

        Assert.Equal("wallet.insufficient_funds", await ProblemCodeAsync(response, HttpStatusCode.UnprocessableEntity));
        Assert.Equal(10m, await alice.Client.BalanceAsync(aliceWallet));
        Assert.Equal(0m, await bob.Client.BalanceAsync(bobWallet));
    }

    [Fact]
    public async Task Unknown_recipient_or_missing_currency_wallet_returns_404()
    {
        var alice = await factory.CreateUserAsync();
        var bob = await factory.CreateUserAsync();
        var aliceWallet = await alice.Client.OpenWalletAsync(initialDeposit: 10m);
        await bob.Client.OpenWalletAsync("EUR"); // Bob has no USD wallet

        var unknown = await alice.Client.TransferAsync(aliceWallet, NewEmail(), 1m);
        var noUsdWallet = await alice.Client.TransferAsync(aliceWallet, bob.Email, 1m);

        Assert.Equal("transfer.recipient_not_found", await ProblemCodeAsync(unknown, HttpStatusCode.NotFound));
        Assert.Equal("transfer.recipient_not_found", await ProblemCodeAsync(noUsdWallet, HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task Sending_to_your_own_wallet_is_rejected()
    {
        var alice = await factory.CreateUserAsync();
        var wallet = await alice.Client.OpenWalletAsync(initialDeposit: 10m);

        var response = await alice.Client.TransferAsync(wallet, alice.Email, 1m);

        Assert.Equal("transfer.same_wallet", await ProblemCodeAsync(response, HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Cannot_send_from_or_read_someone_elses_wallet()
    {
        var alice = await factory.CreateUserAsync();
        var mallory = await factory.CreateUserAsync();
        var aliceWallet = await alice.Client.OpenWalletAsync(initialDeposit: 100m);
        await mallory.Client.OpenWalletAsync();

        var steal = await mallory.Client.TransferAsync(aliceWallet, mallory.Email, 100m);
        var snoop = await mallory.Client.GetAsync($"/api/v1/wallets/{aliceWallet}/transactions", Ct);

        Assert.Equal("wallet.not_found", await ProblemCodeAsync(steal, HttpStatusCode.NotFound));
        Assert.Equal("wallet.not_found", await ProblemCodeAsync(snoop, HttpStatusCode.NotFound));
        Assert.Equal(100m, await alice.Client.BalanceAsync(aliceWallet));
    }

    private static async Task<List<LedgerEntryResponse>> HistoryAsync(HttpClient client, Guid walletId) =>
        (await client.GetFromJsonAsync<List<LedgerEntryResponse>>($"/api/v1/wallets/{walletId}/transactions", Ct))!;
}
