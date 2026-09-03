using AquaErp.Application.Common.Interfaces;
using AquaErp.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AquaErp.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Stamps who and when on every save, and turns a delete of a soft deletable entity into an
/// update. Doing it here means no service can forget, and no service has to remember.
/// </summary>
public sealed class AuditingInterceptor(ICurrentUser currentUser, IDateTimeProvider clock)
    : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null) return;

        var userId = currentUser.UserId;
        var now = clock.UtcNow;

        foreach (var entry in context.ChangeTracker.Entries<AuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedOn = now;
                    entry.Entity.CreatedBy = userId;
                    break;

                case EntityState.Modified:
                    entry.Entity.ModifiedOn = now;
                    entry.Entity.ModifiedBy = userId;
                    // Never let an update overwrite the original creation stamp.
                    entry.Property(e => e.CreatedOn).IsModified = false;
                    entry.Property(e => e.CreatedBy).IsModified = false;
                    break;

                case EntityState.Deleted when entry.Entity is SoftDeletableEntity soft:
                    ConvertToSoftDelete(entry, soft, userId, now);
                    break;
            }
        }
    }

    private static void ConvertToSoftDelete(
        EntityEntry<AuditableEntity> entry, SoftDeletableEntity soft, long? userId, DateTime now)
    {
        entry.State = EntityState.Modified;
        soft.IsDeleted = true;
        soft.DeletedOn = now;
        soft.DeletedBy = userId;
        soft.ModifiedOn = now;
        soft.ModifiedBy = userId;
    }
}
