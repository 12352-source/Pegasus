using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Sls.Infrastructure;

/// <summary>A check that can refuse a save before anything is written (e.g. field permissions).</summary>
public interface ISaveChangesGuard
{
    void Check(DbContext context);
    Task CheckAsync(DbContext context, CancellationToken cancellationToken);
}

/// <summary>Runs every registered <see cref="ISaveChangesGuard"/> first on each save.</summary>
public class SaveGuardInterceptor(IEnumerable<ISaveChangesGuard> guards) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } context)
            foreach (var guard in guards) guard.Check(context);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context)
            foreach (var guard in guards) await guard.CheckAsync(context, cancellationToken);
        return result;
    }
}
