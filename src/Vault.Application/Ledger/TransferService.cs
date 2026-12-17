using Microsoft.EntityFrameworkCore;
using Vault.Application.Abstractions;
using Vault.Application.Audit;
using Vault.Domain.Audit;
using Vault.Domain.Common;
using Vault.Domain.Ledger;
using Vault.Domain.Users;
using Vault.Domain.Wallets;

namespace Vault.Application.Ledger;

public sealed record TransferResponse(
    Guid TransactionId,
    Guid FromWalletId,
    string RecipientEmail,
    string Currency,
    decimal Amount,
    decimal BalanceAfter,
    string? Note,
    DateTimeOffset CreatedAt);

public sealed record LedgerEntryResponse(
    Guid Id,
    Guid TransactionId,
    string Type,
    decimal Amount,
    decimal BalanceAfter,
    string? Counterparty,
    string? Note,
    DateTimeOffset CreatedAt)
{
    public static LedgerEntryResponse From(LedgerEntry e) => new(
        e.Id,
        e.TransactionId,
        e.Type switch
        {
            EntryType.OpeningBalance => "opening_balance",
            EntryType.Deposit => "deposit",
            EntryType.TransferIn => "transfer_in",
            EntryType.TransferOut => "transfer_out",
            _ => "unknown",
        },
        decimal.Round(e.Amount, 2),
        decimal.Round(e.BalanceAfter, 2),
        e.Counterparty,
        e.Note,
        e.CreatedAt);
}

/// <summary>Peer-to-peer transfers between wallets of the same currency, by recipient email.</summary>
public sealed class TransferService(IVaultDbContext db, IdempotentExecutor idempotency, AuditTrail audit, TimeProvider clock)
{
    public Task<Result<Idempotent<TransferResponse>>> TransferAsync(
        Guid userId,
        string? idempotencyKey,
        Guid fromWalletId,
        string? recipientEmail,
        decimal amount,
        string? note,
        CancellationToken cancellationToken)
    {
        var requestHash = IdempotentExecutor.HashRequest("transfer", fromWalletId, recipientEmail?.Trim().ToLowerInvariant(), amount, note);
        return idempotency.ExecuteAsync(
            userId,
            idempotencyKey,
            requestHash,
            () => ExecuteAsync(userId, fromWalletId, recipientEmail, amount, note, cancellationToken),
            cancellationToken);
    }

    private async Task<Result<TransferResponse>> ExecuteAsync(
        Guid userId, Guid fromWalletId, string? recipientEmail, decimal amount, string? note, CancellationToken cancellationToken)
    {
        // 1. Unlocked lookups, to know which rows to lock. Currency and owner never change, so this is safe.
        var source = await db.Wallets.AsNoTracking()
            .Where(w => w.Id == fromWalletId && w.OwnerId == userId)
            .Select(w => new { w.Currency })
            .FirstOrDefaultAsync(cancellationToken);
        if (source is null)
        {
            return WalletErrors.NotFound(fromWalletId);
        }

        if (!Emails.TryNormalize(recipientEmail, out var toEmail))
        {
            return TransferErrors.RecipientNotFound(source.Currency);
        }

        var destination = await db.Wallets.AsNoTracking()
            .Where(w => w.Currency == source.Currency && db.Users.Any(u => u.Id == w.OwnerId && u.Email == toEmail))
            .Select(w => new { w.Id })
            .FirstOrDefaultAsync(cancellationToken);
        if (destination is null)
        {
            return TransferErrors.RecipientNotFound(source.Currency);
        }

        var fromEmail = await db.Users.Where(u => u.Id == userId).Select(u => u.Email).FirstAsync(cancellationToken);

        // 2. Lock both wallets (in id order) and re-read their balances under the lock.
        var locked = (await db.LockWalletsAsync([fromWalletId, destination.Id], cancellationToken)).ToDictionary(w => w.Id);
        var from = locked[fromWalletId];
        var to = locked[destination.Id];

        // 3. Move the money. The domain checks funds against the locked, current balance.
        var posting = MoneyMovement.Transfer(from, fromEmail, to, toEmail, amount, userId, note, clock.GetUtcNow());
        if (!posting.IsSuccess)
        {
            return posting.Error;
        }

        var (transaction, entries) = (posting.Value.Transaction, posting.Value.Entries);
        db.LedgerTransactions.Add(transaction);
        db.LedgerEntries.AddRange(entries);
        audit.Record(AuditActions.TransferSent, userId,
            FormattableString.Invariant($"{amount} {transaction.Currency} from {from.Id} to {to.Id} ({toEmail})"));

        // No SaveChanges here: the executor saves everything in one go, then commits.
        return new TransferResponse(
            transaction.Id, from.Id, toEmail, transaction.Currency, amount,
            decimal.Round(from.Balance, 2), transaction.Note, transaction.CreatedAt);
    }
}
