using Vault.Domain.Ledger;
using Vault.Domain.Wallets;

namespace Vault.UnitTests.Ledger;

public sealed class MoneyMovementTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid UserId = Guid.NewGuid();

    [Fact]
    public void Transfer_writes_two_entries_that_sum_to_zero()
    {
        var from = Funded("USD", 100m);
        var to = Funded("USD", 0m);

        var posting = MoneyMovement.Transfer(from, "a@x.com", to, "b@x.com", 40m, UserId, "  rent  ", Now).Value;

        Assert.Equal(0m, posting.Entries.Sum(e => e.Amount));
        Assert.Equal(60m, from.Balance);
        Assert.Equal(40m, to.Balance);
        Assert.Equal("rent", posting.Transaction.Note);
        Assert.Equal([60m, 40m], posting.Entries.Select(e => e.BalanceAfter));
    }

    [Fact]
    public void Transfer_with_insufficient_funds_changes_nothing()
    {
        var from = Funded("USD", 10m);
        var to = Funded("USD", 0m);

        var result = MoneyMovement.Transfer(from, "a@x.com", to, "b@x.com", 10.01m, UserId, null, Now);

        Assert.Equal("wallet.insufficient_funds", result.Error?.Code);
        Assert.Equal(10m, from.Balance);
        Assert.Equal(0m, to.Balance);
    }

    [Fact]
    public void Transfer_between_currencies_is_rejected()
    {
        var result = MoneyMovement.Transfer(Funded("USD", 10m), "a@x.com", Funded("EUR", 0m), "b@x.com", 1m, UserId, null, Now);

        Assert.Equal("transfer.currency_mismatch", result.Error?.Code);
    }

    [Fact]
    public void Transfer_note_is_limited()
    {
        var result = MoneyMovement.Transfer(
            Funded("USD", 10m), "a@x.com", Funded("USD", 0m), "b@x.com", 1m, UserId, new string('x', 141), Now);

        Assert.Equal("transfer.note_too_long", result.Error?.Code);
    }

    [Fact]
    public void Debit_can_empty_a_wallet_but_never_overdraw_it()
    {
        var wallet = Funded("USD", 25m);

        Assert.True(wallet.Debit(25m, Now).IsSuccess);
        Assert.Equal("wallet.insufficient_funds", wallet.Debit(0.01m, Now).Error?.Code);
        Assert.Equal(0m, wallet.Balance);
    }

    [Fact]
    public void Idempotency_keys_must_be_printable_ascii()
    {
        Assert.True(IdempotencyRecord.IsValidKey(Guid.NewGuid().ToString()));
        Assert.False(IdempotencyRecord.IsValidKey(""));
        Assert.False(IdempotencyRecord.IsValidKey("has space"));
        Assert.False(IdempotencyRecord.IsValidKey(new string('k', 101)));
    }

    private static Wallet Funded(string currency, decimal amount)
    {
        var wallet = Wallet.Open(Guid.NewGuid(), currency, Now).Value;
        if (amount > 0)
        {
            wallet.Credit(amount, Now);
        }

        return wallet;
    }
}
