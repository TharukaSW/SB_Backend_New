using AquaErp.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore.Storage;

namespace AquaErp.Infrastructure.Persistence;

/// <summary>
/// Binds the context to the application layer contract. The DbSet properties on the main
/// partial already satisfy the interface, so only the transaction helpers live here.
/// </summary>

public partial class AquaErpDbContext : IApplicationDbContext
{
    public Task<int> SaveChangesAsync(CancellationToken ct = default)
        => base.SaveChangesAsync(ct);

    public bool HasActiveTransaction => Database.CurrentTransaction is not null;

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken ct = default)
        => Database.BeginTransactionAsync(ct);
}
