using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Vault.Infrastructure.Persistence;
using static Vault.IntegrationTests.TestApi;

namespace Vault.IntegrationTests;

/// <summary>
/// Money must be correct under concurrency, not just in one-request-at-a-time tests.
/// Each test fires requests at the same moment and then checks the totals and the ledger.
/// </summary>
public sealed class ConcurrencyTests(VaultApiFactory factory)
{
    /// <summary>
    /// The Phase 1 bug. Before the fix this ended with a balance of 10.00 instead of 200:
    /// every request read 0, added 10, and the last write won. 19 "successful" deposits vanished.
    /// </summary>
    [Fact]
    public async Task Concurrent_deposits_are_never_lost()
    {
        const int deposits = 20;
        var client = await factory.CreateUserClientAsync();
        var wallet = await client.OpenWalletAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, deposits).Select(_ => client.DepositAsync(wallet, 10m)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(deposits * 10m, await client.BalanceAsync(wallet));
        await AssertLedgerReconcilesAsync(wallet);
    }

    /// <summary>The double-spend: 10 transfers of 20 from a wallet holding 100. Exactly 5 may succeed.</summary>
    [Fact]
    public async Task Concurrent_transfers_can_never_overdraw_a_wallet()
    {
        var alice = await factory.CreateUserAsync();
        var bob = await factory.CreateUserAsync();
        var aliceWallet = await alice.Client.OpenWalletAsync(initialDeposit: 100m);
        var bobWallet = await bob.Client.OpenWalletAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            alice.Client.TransferAsync(aliceWallet, bob.Email, 20m)));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(0m, await alice.Client.BalanceAsync(aliceWallet));
        Assert.Equal(100m, await bob.Client.BalanceAsync(bobWallet));
        await AssertLedgerReconcilesAsync(aliceWallet, bobWallet);
    }

    /// <summary>
    /// A→B and B→A at the same time is the classic deadlock: each request locks its source wallet
    /// and waits forever for the other. Locking in a fixed order (by id) makes it impossible.
    /// </summary>
    [Fact]
    public async Task Opposite_transfers_at_the_same_time_do_not_deadlock()
    {
        var alice = await factory.CreateUserAsync();
        var bob = await factory.CreateUserAsync();
        var aliceWallet = await alice.Client.OpenWalletAsync(initialDeposit: 100m);
        var bobWallet = await bob.Client.OpenWalletAsync(initialDeposit: 100m);

        var aliceToBob = Enumerable.Range(0, 10).Select(_ => alice.Client.TransferAsync(aliceWallet, bob.Email, 5m));
        var bobToAlice = Enumerable.Range(0, 10).Select(_ => bob.Client.TransferAsync(bobWallet, alice.Email, 5m));
        var responses = await Task.WhenAll(aliceToBob.Concat(bobToAlice));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(100m, await alice.Client.BalanceAsync(aliceWallet));
        Assert.Equal(100m, await bob.Client.BalanceAsync(bobWallet));
        await AssertLedgerReconcilesAsync(aliceWallet, bobWallet);
    }

    /// <summary>The ledger is the truth; the balance column is a cache that must always agree with it.</summary>
    private async Task AssertLedgerReconcilesAsync(params Guid[] walletIds)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<VaultDbContext>();
        foreach (var walletId in walletIds)
        {
            var balance = await db.Wallets.Where(w => w.Id == walletId).Select(w => w.Balance).SingleAsync(Ct);
            var ledgerSum = await db.LedgerEntries.Where(e => e.WalletId == walletId).SumAsync(e => e.Amount, Ct);
            Assert.Equal(balance, ledgerSum);
        }
    }
}
