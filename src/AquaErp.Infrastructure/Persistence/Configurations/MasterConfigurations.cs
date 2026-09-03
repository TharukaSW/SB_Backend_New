using AquaErp.Domain.Entities.Masters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaErp.Infrastructure.Persistence.Configurations;

public sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> b)
    {
        b.ToTable("Companies");
        b.Property(x => x.Name).HasMaxLength(200);
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.CurrencyCode).HasMaxLength(5);
        b.Property(x => x.CurrencySymbol).HasMaxLength(10);
    }
}

/// <summary>
/// Every simple code and name master shares the same shape, so one helper configures them all
/// and each type only declares its table.
/// </summary>
internal static class LookupConfig
{
    public static void ApplyCodeName<T>(EntityTypeBuilder<T> b, string table,
        System.Linq.Expressions.Expression<Func<T, object?>> code,
        System.Linq.Expressions.Expression<Func<T, object?>> name) where T : class
    {
        b.ToTable(table);
        b.HasIndex(code).IsUnique();
        b.Property(code).HasMaxLength(40);
        b.Property(name).HasMaxLength(150);
    }
}

public sealed class UnitConfiguration : IEntityTypeConfiguration<Unit>
{
    public void Configure(EntityTypeBuilder<Unit> b)
        => LookupConfig.ApplyCodeName(b, "Units", x => x.Code!, x => x.Name!);
}

public sealed class ItemCategoryConfiguration : IEntityTypeConfiguration<ItemCategory>
{
    public void Configure(EntityTypeBuilder<ItemCategory> b)
        => LookupConfig.ApplyCodeName(b, "ItemCategories", x => x.Code!, x => x.Name!);
}

public sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> b)
        => LookupConfig.ApplyCodeName(b, "Departments", x => x.Code!, x => x.Name!);
}

public sealed class DesignationConfiguration : IEntityTypeConfiguration<Designation>
{
    public void Configure(EntityTypeBuilder<Designation> b)
        => LookupConfig.ApplyCodeName(b, "Designations", x => x.Code!, x => x.Name!);
}

public sealed class PaymentTermConfiguration : IEntityTypeConfiguration<PaymentTerm>
{
    public void Configure(EntityTypeBuilder<PaymentTerm> b)
        => LookupConfig.ApplyCodeName(b, "PaymentTerms", x => x.Code!, x => x.Name!);
}

public sealed class TaxCodeConfiguration : IEntityTypeConfiguration<TaxCode>
{
    public void Configure(EntityTypeBuilder<TaxCode> b)
        => LookupConfig.ApplyCodeName(b, "TaxCodes", x => x.Code!, x => x.Name!);
}

public sealed class DamageReasonConfiguration : IEntityTypeConfiguration<DamageReason>
{
    public void Configure(EntityTypeBuilder<DamageReason> b)
        => LookupConfig.ApplyCodeName(b, "DamageReasons", x => x.Code!, x => x.Name!);
}

public sealed class AdjustmentReasonConfiguration : IEntityTypeConfiguration<AdjustmentReason>
{
    public void Configure(EntityTypeBuilder<AdjustmentReason> b)
        => LookupConfig.ApplyCodeName(b, "AdjustmentReasons", x => x.Code!, x => x.Name!);
}

public sealed class ExpenseTypeConfiguration : IEntityTypeConfiguration<ExpenseType>
{
    public void Configure(EntityTypeBuilder<ExpenseType> b)
        => LookupConfig.ApplyCodeName(b, "ExpenseTypes", x => x.Code!, x => x.Name!);
}

public sealed class BankConfiguration : IEntityTypeConfiguration<Bank>
{
    public void Configure(EntityTypeBuilder<Bank> b)
    {
        LookupConfig.ApplyCodeName(b, "Banks", x => x.Code!, x => x.Name!);
        b.Property(x => x.AccountNo).HasMaxLength(50);
        b.Property(x => x.Branch).HasMaxLength(100);
    }
}

public sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    public void Configure(EntityTypeBuilder<Item> b)
    {
        b.ToTable("Items");
        b.HasIndex(x => x.ItemCode).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.ItemName);
        // The production screens filter on this pair constantly.
        b.HasIndex(x => new { x.ItemType, x.IsProductionItem });
        b.Property(x => x.ItemCode).HasMaxLength(40);
        b.Property(x => x.ItemName).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(500);
        b.Property(x => x.Barcode).HasMaxLength(60);

        b.HasOne(x => x.Category).WithMany(x => x.Items)
            .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Unit).WithMany()
            .HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TaxCode).WithMany()
            .HasForeignKey(x => x.TaxCodeId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class SupplierConfiguration : IEntityTypeConfiguration<Supplier>
{
    public void Configure(EntityTypeBuilder<Supplier> b)
    {
        b.ToTable("Suppliers");
        b.HasIndex(x => x.SupplierCode).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.SupplierName);
        b.Property(x => x.SupplierCode).HasMaxLength(40);
        b.Property(x => x.SupplierName).HasMaxLength(200);
        b.Property(x => x.Address).HasMaxLength(500);

        b.HasOne(x => x.PaymentTerm).WithMany()
            .HasForeignKey(x => x.PaymentTermId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class SupplierItemPriceConfiguration : IEntityTypeConfiguration<SupplierItemPrice>
{
    public void Configure(EntityTypeBuilder<SupplierItemPrice> b)
    {
        b.ToTable("SupplierItemPrices");
        b.HasIndex(x => new { x.SupplierId, x.ItemId, x.EffectiveFrom }).IsUnique();

        b.HasOne(x => x.Supplier).WithMany(x => x.ItemPrices)
            .HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.ToTable("Customers");
        b.HasIndex(x => x.CustomerCode).IsUnique().HasFilter("[IsDeleted] = 0");
        b.HasIndex(x => x.CustomerName);
        b.Property(x => x.CustomerCode).HasMaxLength(40);
        b.Property(x => x.CustomerName).HasMaxLength(200);
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.DeliveryAddress).HasMaxLength(500);
        b.Property(x => x.RouteName).HasMaxLength(100);

        b.HasOne(x => x.PaymentTerm).WithMany()
            .HasForeignKey(x => x.PaymentTermId).OnDelete(DeleteBehavior.SetNull);
    }
}

public sealed class CustomerItemPriceConfiguration : IEntityTypeConfiguration<CustomerItemPrice>
{
    public void Configure(EntityTypeBuilder<CustomerItemPrice> b)
    {
        b.ToTable("CustomerItemPrices");
        b.HasIndex(x => new { x.CustomerId, x.ItemId, x.EffectiveFrom }).IsUnique();

        b.HasOne(x => x.Customer).WithMany(x => x.ItemPrices)
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class DocumentNumberSetupConfiguration : IEntityTypeConfiguration<DocumentNumberSetup>
{
    public void Configure(EntityTypeBuilder<DocumentNumberSetup> b)
    {
        b.ToTable("DocumentNumberSetups");
        b.HasIndex(x => x.TransactionType).IsUnique();
        b.Property(x => x.Prefix).HasMaxLength(10);
        b.Property(x => x.Separator).HasMaxLength(3);
    }
}
