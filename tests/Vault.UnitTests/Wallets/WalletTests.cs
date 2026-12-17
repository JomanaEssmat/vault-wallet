using System.Globalization;
using Vault.Domain.Wallets;

namespace Vault.UnitTests.Wallets;

public sealed class WalletTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid OwnerId = Guid.NewGuid();

    [Theory]
    [InlineData("USD")]
    [InlineData("usd")]
    [InlineData(" eur ")]
    public void Open_normalizes_supported_currency(string currency)
    {
        var result = Wallet.Open(OwnerId, currency, Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(currency.Trim().ToUpperInvariant(), result.Value.Currency);
        Assert.Equal(0m, result.Value.Balance);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XYZ")]
    [InlineData("US")]
    public void Open_rejects_unsupported_currency(string? currency)
    {
        var result = Wallet.Open(OwnerId, currency, Now);

        Assert.False(result.IsSuccess);
        Assert.Equal("wallet.unsupported_currency", result.Error.Code);
    }

    [Theory]
    [InlineData("0", "wallet.amount_not_positive")]
    [InlineData("-5", "wallet.amount_not_positive")]
    [InlineData("1000000.01", "wallet.amount_too_large")]
    [InlineData("10.001", "wallet.amount_too_precise")]
    public void Credit_rejects_invalid_amounts_and_leaves_balance_unchanged(string amount, string expectedCode)
    {
        var wallet = Wallet.Open(OwnerId, "USD", Now).Value;

        var result = wallet.Credit(decimal.Parse(amount, CultureInfo.InvariantCulture), Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(expectedCode, result.Error.Code);
        Assert.Equal(0m, wallet.Balance);
    }

    [Fact]
    public void Credit_adds_to_balance_and_updates_timestamp()
    {
        var wallet = Wallet.Open(OwnerId, "USD", Now).Value;
        var later = Now.AddMinutes(5);

        wallet.Credit(25.50m, later);
        wallet.Credit(10.000m, later);

        Assert.Equal(35.50m, wallet.Balance);
        Assert.Equal(later, wallet.UpdatedAt);
    }
}
