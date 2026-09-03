using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Masters;

public class Supplier : SoftDeletableEntity
{
    public string SupplierCode { get; set; } = null!;
    public string SupplierName { get; set; } = null!;
    public string? ContactPerson { get; set; }
    public string? Phone { get; set; }
    public string? Mobile { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? TaxNo { get; set; }
    public string? BusinessRegNo { get; set; }

    public long? PaymentTermId { get; set; }
    public decimal CreditLimit { get; set; }
    public int CreditDays { get; set; }
    public string? BankName { get; set; }
    public string? BankAccountNo { get; set; }

    public bool IsActive { get; set; } = true;

    public PaymentTerm? PaymentTerm { get; set; }
    public ICollection<SupplierItemPrice> ItemPrices { get; set; } = [];
}

/// <summary>Agreed price per item per supplier, effective dated so history is preserved.</summary>
public class SupplierItemPrice : AuditableEntity
{
    public long SupplierId { get; set; }
    public long ItemId { get; set; }
    public decimal UnitPrice { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;

    public Supplier Supplier { get; set; } = null!;
    public Item Item { get; set; } = null!;
}
