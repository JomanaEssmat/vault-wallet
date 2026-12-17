using Vault.Domain.Common;

namespace Vault.Domain.Wallets;

/// <summary>Every way a wallet operation can fail, in one place. Codes are part of the public API contract.</summary>
public static class WalletErrors
{
    public static Error NotFound(Guid id) =>
        Error.NotFound("wallet.not_found", $"Wallet '{id}' was not found.");

    public static Error UnsupportedCurrency(string? currency) =>
        Error.Validation(
            "wallet.unsupported_currency",
            $"Currency '{currency}' is not supported. Supported: {string.Join(", ", Currencies.All)}.");

    public static Error AlreadyExists(string currency) =>
        Error.Conflict("wallet.already_exists", $"You already have a {currency} wallet.");

    public static Error InsufficientFunds =>
        Error.BusinessRule("wallet.insufficient_funds", "The wallet does not have enough money for this.");

    public static Error AmountNotPositive =>
        Error.Validation("wallet.amount_not_positive", "Amount must be greater than zero.");

    public static Error AmountTooLarge =>
        Error.Validation(
            "wallet.amount_too_large",
            $"Amount must not exceed {Wallet.MaxTransactionAmount:N0} per transaction.");

    public static Error AmountTooPrecise =>
        Error.Validation("wallet.amount_too_precise", "Amount must have at most 2 decimal places.");
}
