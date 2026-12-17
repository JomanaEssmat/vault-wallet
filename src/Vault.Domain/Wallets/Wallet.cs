using Vault.Domain.Common;

namespace Vault.Domain.Wallets;

/// <summary>
/// A wallet holding money in a single currency.
/// All state changes go through methods that enforce the rules; setters are private
/// so no other code can put a wallet into an invalid state.
/// </summary>
public sealed class Wallet
{
    public const decimal MaxTransactionAmount = 1_000_000m;

    // Required by EF Core to materialise rows.
    private Wallet() { }

    public Guid Id { get; private set; }

    /// <summary>The user who owns this wallet. Every query filters on it (no IDOR).</summary>
    public Guid OwnerId { get; private set; }

    public string Currency { get; private set; } = null!;

    /// <summary>
    /// A cached total of this wallet's ledger entries, kept for fast reads.
    /// Invariant: Balance == SUM(ledger_entries.amount). Only changed while the row is locked.
    /// </summary>
    public decimal Balance { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Result<Wallet> Open(Guid ownerId, string? currency, DateTimeOffset now)
    {
        var normalized = currency?.Trim().ToUpperInvariant();
        if (!Currencies.IsSupported(normalized))
        {
            return WalletErrors.UnsupportedCurrency(currency);
        }

        return new Wallet
        {
            // Version 7 GUIDs are time-ordered, so new rows append to the index instead of fragmenting it.
            Id = Guid.CreateVersion7(now),
            OwnerId = ownerId,
            Currency = normalized!,
            Balance = 0m,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public Result Credit(decimal amount, DateTimeOffset now)
    {
        if (ValidateAmount(amount) is { } error)
        {
            return error;
        }

        Balance += amount;
        UpdatedAt = now;
        return Result.Success();
    }

    public Result Debit(decimal amount, DateTimeOffset now)
    {
        if (ValidateAmount(amount) is { } error)
        {
            return error;
        }

        if (amount > Balance)
        {
            return WalletErrors.InsufficientFunds;
        }

        Balance -= amount;
        UpdatedAt = now;
        return Result.Success();
    }

    private static Error? ValidateAmount(decimal amount)
    {
        if (amount <= 0m)
        {
            return WalletErrors.AmountNotPositive;
        }

        if (amount > MaxTransactionAmount)
        {
            return WalletErrors.AmountTooLarge;
        }

        // 10.00 is fine, 10.001 is not. decimal.Scale would wrongly reject 10.000.
        if (decimal.Round(amount, 2) != amount)
        {
            return WalletErrors.AmountTooPrecise;
        }

        return null;
    }
}
