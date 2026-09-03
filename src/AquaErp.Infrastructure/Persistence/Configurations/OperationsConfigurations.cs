using AquaErp.Domain.Entities.Inventory;
using AquaErp.Domain.Entities.Production;
using AquaErp.Domain.Entities.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaErp.Infrastructure.Persistence.Configurations;

public sealed class StockLedgerConfiguration : IEntityTypeConfiguration<StockLedger>
{
    public void Configure(EntityTypeBuilder<StockLedger> b)
    {
        b.ToTable("StockLedgers");
        // The item movement report reads by item across a date window; this covers it.
        b.HasIndex(x => new { x.ItemId, x.MovementDate });
        b.HasIndex(x => x.MovementDate);
        b.HasIndex(x => new { x.SourceTransactionType, x.SourceDocumentId });
        b.Property(x => x.SourceDocumentNo).HasMaxLength(40);
        b.Property(x => x.BatchNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(500);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class StockBalanceConfiguration : IEntityTypeConfiguration<StockBalance>
{
    public void Configure(EntityTypeBuilder<StockBalance> b)
    {
        b.ToTable("StockBalances");
        b.HasIndex(x => x.ItemId).IsUnique();
        b.Ignore(x => x.AvailableQuantity);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class StockAdjustmentConfiguration : IEntityTypeConfiguration<StockAdjustment>
{
    public void Configure(EntityTypeBuilder<StockAdjustment> b)
    {
        b.ToTable("StockAdjustments");
        b.HasIndex(x => x.AdjustmentNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.AdjustmentDate);
        b.Property(x => x.AdjustmentNo).HasMaxLength(40);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.AdjustmentReason).WithMany()
            .HasForeignKey(x => x.AdjustmentReasonId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.StockAdjustment)
            .HasForeignKey(x => x.StockAdjustmentId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class StockAdjustmentLineConfiguration : IEntityTypeConfiguration<StockAdjustmentLine>
{
    public void Configure(EntityTypeBuilder<StockAdjustmentLine> b)
    {
        b.ToTable("StockAdjustmentLines");
        b.HasIndex(x => x.ItemId);
        b.Property(x => x.Remarks).HasMaxLength(500);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalesOrderConfiguration : IEntityTypeConfiguration<SalesOrder>
{
    public void Configure(EntityTypeBuilder<SalesOrder> b)
    {
        b.ToTable("SalesOrders");
        b.HasIndex(x => x.OrderNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.OrderDate);
        b.HasIndex(x => new { x.CustomerId, x.Status });
        b.Property(x => x.OrderNo).HasMaxLength(40);
        b.Property(x => x.CustomerReferenceNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.Customer).WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.SalesOrder)
            .HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Dispatches).WithOne(x => x.SalesOrder)
            .HasForeignKey(x => x.SalesOrderId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class SalesOrderLineConfiguration : IEntityTypeConfiguration<SalesOrderLine>
{
    public void Configure(EntityTypeBuilder<SalesOrderLine> b)
    {
        b.ToTable("SalesOrderLines");
        b.HasIndex(x => x.ItemId);
        b.Ignore(x => x.PendingQuantity);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TaxCode).WithMany()
            .HasForeignKey(x => x.TaxCodeId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class DispatchConfiguration : IEntityTypeConfiguration<Dispatch>
{
    public void Configure(EntityTypeBuilder<Dispatch> b)
    {
        b.ToTable("Dispatches");
        b.HasIndex(x => x.DispatchNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.DispatchDate);
        b.HasIndex(x => x.SalesOrderId);
        b.Property(x => x.DispatchNo).HasMaxLength(40);
        b.Property(x => x.VehicleNo).HasMaxLength(40);
        b.Property(x => x.DriverName).HasMaxLength(150);
        b.Property(x => x.RouteName).HasMaxLength(100);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.Customer).WithMany()
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.Dispatch)
            .HasForeignKey(x => x.DispatchId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DispatchLineConfiguration : IEntityTypeConfiguration<DispatchLine>
{
    public void Configure(EntityTypeBuilder<DispatchLine> b)
    {
        b.ToTable("DispatchLines");
        b.HasIndex(x => x.ItemId);
        b.Property(x => x.BatchNo).HasMaxLength(60);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SalesOrderLine).WithMany()
            .HasForeignKey(x => x.SalesOrderLineId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class BillOfMaterialConfiguration : IEntityTypeConfiguration<BillOfMaterial>
{
    public void Configure(EntityTypeBuilder<BillOfMaterial> b)
    {
        b.ToTable("BillOfMaterials");
        b.HasIndex(x => new { x.ItemId, x.Version }).IsUnique();
        b.Property(x => x.Version).HasMaxLength(20);
        b.Property(x => x.Remarks).HasMaxLength(500);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.BillOfMaterial)
            .HasForeignKey(x => x.BillOfMaterialId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class BillOfMaterialLineConfiguration : IEntityTypeConfiguration<BillOfMaterialLine>
{
    public void Configure(EntityTypeBuilder<BillOfMaterialLine> b)
    {
        b.ToTable("BillOfMaterialLines");
        b.Property(x => x.Remarks).HasMaxLength(500);

        b.HasOne(x => x.ComponentItem).WithMany()
            .HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class ProductionOrderConfiguration : IEntityTypeConfiguration<ProductionOrder>
{
    public void Configure(EntityTypeBuilder<ProductionOrder> b)
    {
        b.ToTable("ProductionOrders");
        b.HasIndex(x => x.ProductionNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.ProductionDate);
        b.HasIndex(x => new { x.ItemId, x.Status });
        b.Property(x => x.ProductionNo).HasMaxLength(40);
        b.Property(x => x.ShiftName).HasMaxLength(60);
        b.Property(x => x.Supervisor).HasMaxLength(150);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.BillOfMaterial).WithMany()
            .HasForeignKey(x => x.BillOfMaterialId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Consumptions).WithOne(x => x.ProductionOrder)
            .HasForeignKey(x => x.ProductionOrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class ProductionConsumptionConfiguration : IEntityTypeConfiguration<ProductionConsumption>
{
    public void Configure(EntityTypeBuilder<ProductionConsumption> b)
    {
        b.ToTable("ProductionConsumptions");
        b.HasIndex(x => x.ComponentItemId);
        b.Property(x => x.BatchNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.Ignore(x => x.VarianceQuantity);

        b.HasOne(x => x.ComponentItem).WithMany()
            .HasForeignKey(x => x.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
    }
}
