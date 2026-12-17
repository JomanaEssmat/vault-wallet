using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Vault.Application.Abstractions;
using Vault.Domain.Audit;
using Vault.Domain.Ledger;
using Vault.Domain.Users;
using Vault.Domain.Wallets;

namespace Vault.Infrastructure.Persistence;

public sealed class VaultDbContext(DbContextOptions<VaultDbContext> options)
    : DbContext(options), IVaultDbContext
{
    public DbSet<User> Users => Set<User>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<Wallet> Wallets => Set<Wallet>();

    public DbSet<LedgerTransaction> LedgerTransactions => Set<LedgerTransaction>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        Database.BeginTransactionAsync(cancellationToken);

    public async Task<IReadOnlyList<Wallet>> LockWalletsAsync(IReadOnlyCollection<Guid> walletIds, CancellationToken cancellationToken)
    {
        var ids = walletIds.Distinct().ToArray();

        // ORDER BY id makes every request take locks in the same order: no deadlocks.
        // xmin is a system column, so SELECT * leaves it out; EF needs it as the row version.
        return await Wallets
            .FromSql($"SELECT *, xmin FROM wallets WHERE id = ANY({ids}) ORDER BY id FOR UPDATE")
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> TryClaimIdempotencyKeyAsync(IdempotencyRecord record, CancellationToken cancellationToken)
    {
        var inserted = await Database.ExecuteSqlAsync(
            $"""
            INSERT INTO idempotency_records (user_id, key, request_hash, created_at)
            VALUES ({record.UserId}, {record.Key}, {record.RequestHash}, {record.CreatedAt})
            ON CONFLICT (user_id, key) DO NOTHING
            """,
            cancellationToken);

        return inserted == 1;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(VaultDbContext).Assembly);
}
