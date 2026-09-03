using AquaErp.Domain.Entities.Procurement;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaErp.Infrastructure.Persistence.Configurations;

public sealed class PurchaseOrderConfiguration : IEntityTypeConfiguration<PurchaseOrder>
{
    public void Configure(EntityTypeBuilder<PurchaseOrder> b)
    {
        b.ToTable("PurchaseOrders");
        b.HasIndex(x => x.PoNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.PoDate);
        b.HasIndex(x => new { x.SupplierId, x.Status });
        b.Property(x => x.PoNo).HasMaxLength(40);
        b.Property(x => x.SupplierReferenceNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        // Derived from IsDirect; nothing to store.
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.Supplier).WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.PaymentTerm).WithMany()
            .HasForeignKey(x => x.PaymentTermId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Lines).WithOne(x => x.PurchaseOrder)
            .HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PurchaseOrderLineConfiguration : IEntityTypeConfiguration<PurchaseOrderLine>
{
    public void Configure(EntityTypeBuilder<PurchaseOrderLine> b)
    {
        b.ToTable("PurchaseOrderLines");
        b.HasIndex(x => x.ItemId);
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.Ignore(x => x.PendingQuantity);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TaxCode).WithMany()
            .HasForeignKey(x => x.TaxCodeId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class GrnConfiguration : IEntityTypeConfiguration<Grn>
{
    public void Configure(EntityTypeBuilder<Grn> b)
    {
        b.ToTable("Grns");
        b.HasIndex(x => x.GrnNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.GrnDate);
        b.HasIndex(x => new { x.SupplierId, x.Status });
        b.HasIndex(x => x.PurchaseOrderId);
        b.Property(x => x.GrnNo).HasMaxLength(40);
        b.Property(x => x.SupplierInvoiceNo).HasMaxLength(60);
        b.Property(x => x.DeliveryNoteNo).HasMaxLength(60);
        b.Property(x => x.VehicleNo).HasMaxLength(40);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.Supplier).WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.PurchaseOrder).WithMany()
            .HasForeignKey(x => x.PurchaseOrderId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.Grn)
            .HasForeignKey(x => x.GrnId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class GrnLineConfiguration : IEntityTypeConfiguration<GrnLine>
{
    public void Configure(EntityTypeBuilder<GrnLine> b)
    {
        b.ToTable("GrnLines");
        b.HasIndex(x => x.ItemId);
        b.HasIndex(x => x.PurchaseOrderLineId);
        b.Property(x => x.BatchNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(500);
        b.Ignore(x => x.ReturnableQuantity);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.PurchaseOrderLine).WithMany()
            .HasForeignKey(x => x.PurchaseOrderLineId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TaxCode).WithMany()
            .HasForeignKey(x => x.TaxCodeId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class SupplierReturnConfiguration : IEntityTypeConfiguration<SupplierReturn>
{
    public void Configure(EntityTypeBuilder<SupplierReturn> b)
    {
        b.ToTable("SupplierReturns");
        b.HasIndex(x => x.ReturnNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.ReturnDate);
        b.HasIndex(x => new { x.SupplierId, x.Status });
        b.Property(x => x.ReturnNo).HasMaxLength(40);
        b.Property(x => x.DebitNoteNo).HasMaxLength(60);
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.Supplier).WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Grn).WithMany()
            .HasForeignKey(x => x.GrnId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.SupplierReturn)
            .HasForeignKey(x => x.SupplierReturnId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class SupplierReturnLineConfiguration : IEntityTypeConfiguration<SupplierReturnLine>
{
    public void Configure(EntityTypeBuilder<SupplierReturnLine> b)
    {
        b.ToTable("SupplierReturnLines");
        b.HasIndex(x => x.ItemId);
        b.Property(x => x.Remarks).HasMaxLength(500);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.GrnLine).WithMany()
            .HasForeignKey(x => x.GrnLineId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DamageNoteConfiguration : IEntityTypeConfiguration<DamageNote>
{
    public void Configure(EntityTypeBuilder<DamageNote> b)
    {
        b.ToTable("DamageNotes");
        b.HasIndex(x => x.DamageNoteNo).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.DamageDate);
        b.HasIndex(x => x.Status);
        b.Property(x => x.DamageNoteNo).HasMaxLength(40);
        b.Property(x => x.ReportedBy).HasMaxLength(150);
        b.Property(x => x.Remarks).HasMaxLength(1000);
        b.Property(x => x.CancelReason).HasMaxLength(500);
        b.Ignore(x => x.TransactionType);

        b.HasOne(x => x.DamageReason).WithMany()
            .HasForeignKey(x => x.DamageReasonId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Grn).WithMany()
            .HasForeignKey(x => x.GrnId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Supplier).WithMany()
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Lines).WithOne(x => x.DamageNote)
            .HasForeignKey(x => x.DamageNoteId).OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class DamageNoteLineConfiguration : IEntityTypeConfiguration<DamageNoteLine>
{
    public void Configure(EntityTypeBuilder<DamageNoteLine> b)
    {
        b.ToTable("DamageNoteLines");
        b.HasIndex(x => x.ItemId);
        b.Property(x => x.BatchNo).HasMaxLength(60);
        b.Property(x => x.Remarks).HasMaxLength(500);

        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
    }
}
