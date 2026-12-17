using Vault.Domain.Common;
using Vault.Domain.Wallets;

namespace Vault.Domain.Ledger;

public enum TransactionType
{
    OpeningBalance,
    Deposit,
    Transfer,
}

public enum EntryType
{
    OpeningBalance,
    Deposit,
    TransferIn,
    TransferOut,
}

/// <summary>One business event that moved money (a deposit, a transfer). Never updated or deleted.</summary>
public sealed class LedgerTransaction
{
    public const int MaxNoteLength = 140;

    private LedgerTransaction() { }

    public Guid Id { get; private set; }

    public TransactionType Type { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = null!;

    /// <summary>Null for deposits: that money comes from outside the system.</summary>
    public Guid? SourceWalletId { get; private set; }

    public Guid DestinationWalletId { get; private set; }

    public Guid InitiatedByUserId { get; private set; }

    public string? Note { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    internal static LedgerTransaction Create(
        TransactionType type, decimal amount, string currency, Guid? sourceWalletId, Guid destinationWalletId,
        Guid initiatedBy, string? note, DateTimeOffset now) => new()
        {
            Id = Guid.CreateVersion7(now),
            Type = type,
            Amount = amount,
            Currency = currency,
            SourceWalletId = sourceWalletId,
            DestinationWalletId = destinationWalletId,
            InitiatedByUserId = initiatedBy,
            Note = note,
            CreatedAt = now,
        };
}

/// <summary>
/// One line on one wallet's statement. Append-only: a mistake is corrected by a new entry,
/// never by editing history. A transfer writes two entries that sum to zero.
/// </summary>
public sealed class LedgerEntry
{
    private LedgerEntry() { }

    public Guid Id { get; private set; }

    public Guid TransactionId { get; private set; }

    public Guid WalletId { get; private set; }

    public EntryType Type { get; private set; }

    /// <summary>Signed: positive adds money to the wallet, negative takes it out.</summary>
    public decimal Amount { get; private set; }

    /// <summary>The wallet balance right after this entry: a statement can be shown without recomputing.</summary>
    public decimal BalanceAfter { get; private set; }

    /// <summary>The other side of a transfer (an email), for display.</summary>
    public string? Counterparty { get; private set; }

    public string? Note { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    internal static LedgerEntry Create(
        LedgerTransaction transaction, Wallet wallet, EntryType type, decimal signedAmount, string? counterparty) => new()
        {
            Id = Guid.CreateVersion7(transaction.CreatedAt),
            TransactionId = transaction.Id,
            WalletId = wallet.Id,
            Type = type,
            Amount = signedAmount,
            BalanceAfter = wallet.Balance,
            Counterparty = counterparty,
            Note = transaction.Note,
            CreatedAt = transaction.CreatedAt,
        };
}

/// <summary>The rows one money movement produces: a transaction and its entries.</summary>
public sealed record Posting(LedgerTransaction Transaction, IReadOnlyList<LedgerEntry> Entries);

/// <summary>
/// The only way money moves. Callers must hold a row lock on every wallet passed in,
/// so balance checks and updates cannot interleave with another request.
/// </summary>
public static class MoneyMovement
{
    public static Result<Posting> Deposit(Wallet wallet, decimal amount, Guid userId, DateTimeOffset now)
    {
        var credited = wallet.Credit(amount, now);
        if (!credited.IsSuccess)
        {
            return credited.Error;
        }

        var transaction = LedgerTransaction.Create(
            TransactionType.Deposit, amount, wallet.Currency, sourceWalletId: null, wallet.Id, userId, note: null, now);

        return new Posting(transaction, [LedgerEntry.Create(transaction, wallet, EntryType.Deposit, amount, counterparty: null)]);
    }

    public static Result<Posting> Transfer(
        Wallet from, string fromEmail, Wallet to, string toEmail, decimal amount, Guid userId, string? note, DateTimeOffset now)
    {
        if (from.Id == to.Id)
        {
            return TransferErrors.SameWallet;
        }

        if (from.Currency != to.Currency)
        {
            return TransferErrors.CurrencyMismatch;
        }

        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > LedgerTransaction.MaxNoteLength })
        {
            return TransferErrors.NoteTooLong;
        }

        // Debit first: if it fails (insufficient funds, bad amount) nothing has changed yet.
        var debited = from.Debit(amount, now);
        if (!debited.IsSuccess)
        {
            return debited.Error;
        }

        var credited = to.Credit(amount, now);
        if (!credited.IsSuccess)
        {
            return credited.Error;
        }

        var transaction = LedgerTransaction.Create(TransactionType.Transfer, amount, from.Currency, from.Id, to.Id, userId, note, now);
        return new Posting(transaction,
        [
            LedgerEntry.Create(transaction, from, EntryType.TransferOut, -amount, counterparty: toEmail),
            LedgerEntry.Create(transaction, to, EntryType.TransferIn, amount, counterparty: fromEmail),
        ]);
    }
}

public static class TransferErrors
{
    public static Error SameWallet =>
        Error.Validation("transfer.same_wallet", "You can't send money to the same wallet.");

    public static Error CurrencyMismatch =>
        Error.BusinessRule("transfer.currency_mismatch", "Both wallets must use the same currency.");

    public static Error NoteTooLong =>
        Error.Validation("transfer.note_too_long", $"The note can be at most {LedgerTransaction.MaxNoteLength} characters.");

    public static Error RecipientNotFound(string currency) =>
        Error.NotFound("transfer.recipient_not_found", $"No user with that email has a {currency} wallet.");
}
