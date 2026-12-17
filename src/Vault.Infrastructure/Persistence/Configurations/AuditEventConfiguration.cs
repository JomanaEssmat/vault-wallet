using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Vault.Domain.Audit;

namespace Vault.Infrastructure.Persistence.Configurations;

internal sealed class AuditEventConfiguration : IEntityTypeConfiguration<AuditEvent>
{
    public void Configure(EntityTypeBuilder<AuditEvent> builder)
    {
        builder.ToTable("audit_events");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.Action).HasMaxLength(64);
        builder.Property(e => e.IpAddress).HasMaxLength(45); // max IPv6 text length
        builder.Property(e => e.UserAgent).HasMaxLength(AuditEvent.MaxUserAgentLength);
        builder.Property(e => e.Details).HasMaxLength(AuditEvent.MaxDetailsLength);

        // "Show me everything this user did, newest first" is the main query.
        builder.HasIndex(e => new { e.UserId, e.OccurredAt });

        // No foreign key to users on purpose: the audit trail must survive even if a user is deleted.
    }
}
