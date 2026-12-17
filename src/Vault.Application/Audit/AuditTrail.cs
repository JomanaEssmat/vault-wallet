using Vault.Application.Abstractions;
using Vault.Domain.Audit;

namespace Vault.Application.Audit;

/// <summary>
/// Stages an audit event on the current unit of work. It is saved by the same SaveChanges
/// call as the action it describes: both are stored, or neither is.
/// </summary>
public sealed class AuditTrail(IVaultDbContext db, IRequestContext request, TimeProvider clock)
{
    public void Record(string action, Guid? userId, string? details = null) =>
        db.AuditEvents.Add(AuditEvent.Create(
            action,
            userId,
            request.IpAddress,
            request.UserAgent,
            details,
            clock.GetUtcNow()));
}
