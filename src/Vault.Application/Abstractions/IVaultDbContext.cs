using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Vault.Domain.Audit;
using Vault.Domain.Ledger;
using Vault.Domain.Users;
using Vault.Domain.Wallets;

namespace Vault.Application.Abstractions;

/// <summary>
/// The slice of the database the application layer is allowed to see.
/// Implemented in Infrastructure, so this layer never depends on Postgres directly.
/// </summary>
public interface IVaultDbContext
{
    DbSet<User> Users { get; }

    DbSet<RefreshToken> RefreshTokens { get; }

    DbSet<Wallet> Wallets { get; }

    DbSet<LedgerTransaction> LedgerTransactions { get; }

    DbSet<LedgerEntry> LedgerEntries { get; }

    DbSet<IdempotencyRecord> IdempotencyRecords { get; }

    DbSet<AuditEvent> AuditEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken);

    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Loads wallets with a row lock (SELECT ... FOR UPDATE) held until the transaction ends.
    /// Any other request touching the same wallets waits here, so they run one at a time.
    /// Rows are always locked in id order, so two transfers in opposite directions can't deadlock.
    /// </summary>
    Task<IReadOnlyList<Wallet>> LockWalletsAsync(IReadOnlyCollection<Guid> walletIds, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the record unless (user, key) already exists. If another transaction is inserting the
    /// same key right now, the database makes this call wait until that transaction finishes.
    /// </summary>
    /// <returns><c>true</c> if this request now owns the key.</returns>
    Task<bool> TryClaimIdempotencyKeyAsync(IdempotencyRecord record, CancellationToken cancellationToken);
}
