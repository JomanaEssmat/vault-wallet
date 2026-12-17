using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vault.Domain.Users;

namespace Vault.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.Property(u => u.Email).HasMaxLength(Emails.MaxLength);
        builder.Property(u => u.PasswordHash).HasMaxLength(256);

        // The real guarantee against duplicate accounts, even when two sign-ups race.
        builder.HasIndex(u => u.Email).IsUnique();

        // Optimistic concurrency via Postgres' xmin system column: two parallel requests
        // updating the same user (e.g. failed-login counter) cannot silently overwrite each other.
        builder.Property<uint>("Version").IsRowVersion();
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(t => t.Id);
        builder.Property(t => t.Id).ValueGeneratedNever();
        builder.Property(t => t.TokenHash).HasMaxLength(64);
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => t.FamilyId);

        builder.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);

        // Two parallel refreshes with the same token: only one can rotate it, the other gets a 409.
        builder.Property<uint>("Version").IsRowVersion();
    }
}
