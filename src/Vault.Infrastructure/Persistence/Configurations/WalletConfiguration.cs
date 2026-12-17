using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vault.Domain.Users;
using Vault.Domain.Wallets;

namespace Vault.Infrastructure.Persistence.Configurations;

internal sealed class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {
        builder.ToTable("wallets", table =>
        {
            // Defence in depth: even if application code has a bug, the database
            // itself refuses to store a negative balance.
            table.HasCheckConstraint("ck_wallets_balance_non_negative", "balance >= 0");
        });

        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.Property(w => w.Currency).HasMaxLength(3).IsFixedLength();

        // Never use float/double for money. numeric(19,4) is exact.
        builder.Property(w => w.Balance).HasPrecision(19, 4);

        builder.HasOne<User>().WithMany().HasForeignKey(w => w.OwnerId).OnDelete(DeleteBehavior.Restrict);

        // One wallet per currency per user, enforced by the database. Also serves "list my wallets".
        builder.HasIndex(w => new { w.OwnerId, w.Currency }).IsUnique();

        // Safety net behind the row locks: if any future code path updates a wallet without
        // locking it first, the stale write fails with a 409 instead of silently losing money.
        builder.Property<uint>("Version").IsRowVersion();
    }
}
