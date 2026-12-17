using Microsoft.EntityFrameworkCore;
using Vault.Application.Abstractions;
using Vault.Application.Audit;
using Vault.Application.Ledger;
using Vault.Domain.Audit;
using Vault.Domain.Common;
using Vault.Domain.Ledger;
using Vault.Domain.Wallets;

namespace Vault.Application.Wallets;

/// <summary>
/// Every method takes the caller's user id and filters on it. A wallet that exists but belongs
/// to someone else is reported as "not found", never "forbidden", so ids cannot be probed (no IDOR).
/// </summary>
public sealed class WalletService(IVaultDbContext db, IdempotentExecutor idempotency, AuditTrail audit, TimeProvider clock)
{
    public const int MaxHistoryPageSize = 100;

    public async Task<IReadOnlyList<WalletResponse>> ListAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        var wallets = await db.Wallets
            .AsNoTracking()
            .Where(w => w.OwnerId == ownerId)
            .OrderBy(w => w.CreatedAt)
            .ToListAsync(cancellationToken);

        return wallets.ConvertAll(WalletResponse.From);
    }

    public async Task<Result<WalletResponse>> OpenAsync(Guid ownerId, string? currency, CancellationToken cancellationToken)
    {
        var opened = Wallet.Open(ownerId, currency, clock.GetUtcNow());
        if (!opened.IsSuccess)
        {
            return opened.Error;
        }

        var wallet = opened.Value;
        if (await db.Wallets.AnyAsync(w => w.OwnerId == ownerId && w.Currency == wallet.Currency, cancellationToken))
        {
            return WalletErrors.AlreadyExists(wallet.Currency);
        }

        db.Wallets.Add(wallet);
        audit.Record(AuditActions.WalletOpened, ownerId, $"wallet {wallet.Id} ({wallet.Currency})");
        await db.SaveChangesAsync(cancellationToken);
        return WalletResponse.From(wallet);
    }

    public async Task<Result<WalletResponse>> GetAsync(Guid ownerId, Guid id, CancellationToken cancellationToken)
    {
        var wallet = await db.Wallets
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id && w.OwnerId == ownerId, cancellationToken);

        return wallet is null ? WalletErrors.NotFound(id) : WalletResponse.From(wallet);
    }

    public Task<Result<Idempotent<WalletResponse>>> DepositAsync(
        Guid ownerId, Guid id, decimal amount, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var requestHash = IdempotentExecutor.HashRequest("deposit", id, amount);
        return idempotency.ExecuteAsync<WalletResponse>(ownerId, idempotencyKey, requestHash, async () =>
        {
            // FIX for the Phase 1 lost-update bug: the row is locked before reading the balance,
            // so concurrent deposits queue up instead of overwriting each other.
            var locked = await db.LockWalletsAsync([id], cancellationToken);
            var wallet = locked.SingleOrDefault(w => w.OwnerId == ownerId);
            if (wallet is null)
            {
                return WalletErrors.NotFound(id);
            }

            var posting = MoneyMovement.Deposit(wallet, amount, ownerId, clock.GetUtcNow());
            if (!posting.IsSuccess)
            {
                return posting.Error;
            }

            db.LedgerTransactions.Add(posting.Value.Transaction);
            db.LedgerEntries.AddRange(posting.Value.Entries);
            audit.Record(AuditActions.WalletDeposit, ownerId, FormattableString.Invariant($"{amount} {wallet.Currency} into {wallet.Id}"));
            return WalletResponse.From(wallet);
        }, cancellationToken);
    }

    /// <summary>The wallet's statement, newest first.</summary>
    public async Task<Result<IReadOnlyList<LedgerEntryResponse>>> HistoryAsync(
        Guid ownerId, Guid id, int limit, CancellationToken cancellationToken)
    {
        if (!await db.Wallets.AnyAsync(w => w.Id == id && w.OwnerId == ownerId, cancellationToken))
        {
            return WalletErrors.NotFound(id);
        }

        var entries = await db.LedgerEntries
            .AsNoTracking()
            .Where(e => e.WalletId == id)
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Take(Math.Clamp(limit, 1, MaxHistoryPageSize))
            .ToListAsync(cancellationToken);

        return entries.ConvertAll(LedgerEntryResponse.From);
    }
}
