using Vault.Domain.Wallets;

namespace Vault.Application.Wallets;

/// <summary>
/// What clients see. Entities are never serialized directly, so adding a column
/// can never accidentally leak data through the API.
/// </summary>
public sealed record WalletResponse(
    Guid Id,
    string Currency,
    decimal Balance,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static WalletResponse From(Wallet wallet) =>
        // The column stores 4 decimals (room for fees/FX later); clients see 2 (150.75, not 150.7500).
        new(wallet.Id, wallet.Currency, decimal.Round(wallet.Balance, 2), wallet.CreatedAt, wallet.UpdatedAt);
}
