using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Sls.Domain;

namespace Sls.Infrastructure;

/// <summary>Who is making the current change. Phase 2 adds the signed-in website user.</summary>
public interface ICurrentUser
{
    int UserId { get; }
}

/// <summary>Scheduled jobs, the loan load API and the dev seeder act as SYSTEM.</summary>
public sealed class SystemCurrentUser : ICurrentUser
{
    public int UserId => AppUser.SystemUserId;
}

/// <summary>Fills the created / updated columns on every save so no caller can forget them.</summary>
public class AuditStampInterceptor(ICurrentUser currentUser, TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null) return;
        var now = clock.GetUtcNow().UtcDateTime;

        foreach (var entry in context.ChangeTracker.Entries<AuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAtUtc = now;
                    entry.Entity.CreatedByUserId = currentUser.UserId;
                    entry.Entity.UpdatedAtUtc = now;
                    entry.Entity.UpdatedByUserId = currentUser.UserId;
                    break;
                case EntityState.Modified:
                    entry.Property(e => e.CreatedAtUtc).IsModified = false;
                    entry.Property(e => e.CreatedByUserId).IsModified = false;
                    entry.Entity.UpdatedAtUtc = now;
                    entry.Entity.UpdatedByUserId = currentUser.UserId;
                    break;
            }
        }
    }
}
