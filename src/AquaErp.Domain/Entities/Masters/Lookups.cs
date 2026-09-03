using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Masters;

public class Company : AuditableEntity
{
    public string Name { get; set; } = null!;
    public string? RegistrationNo { get; set; }
    public string? TaxNo { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? LogoPath { get; set; }
    public string CurrencyCode { get; set; } = "LKR";
    public string CurrencySymbol { get; set; } = "Rs.";
    /// <summary>Master switch for GL posting. When off, documents post stock only.</summary>
    public bool PostToGl { get; set; } = true;
    /// <summary>Blocks a document from saving when its GL mapping is incomplete, instead of posting a half entry.</summary>
    public bool BlockOnMissingGlMapping { get; set; } = true;
    public int StandardWorkHoursPerDay { get; set; } = 8;
}

public class Unit : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    /// <summary>Decimal places allowed on quantities in this unit. 0 for bottles, 3 for litres.</summary>
    public int DecimalPlaces { get; set; } = 2;
    public bool IsActive { get; set; } = true;
}

public class ItemCategory : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    /// <summary>Overrides the default inventory GL account for items in this category.</summary>
    public long? InventoryAccountId { get; set; }
    public long? CogsAccountId { get; set; }
    public long? SalesAccountId { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<Item> Items { get; set; } = [];
}

public class Department : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}

public class Designation : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}

public class PaymentTerm : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public int CreditDays { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A VAT or NBT rate that can be applied per document line.</summary>
public class TaxCode : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public decimal Rate { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Reason categories for damage notes, for example Breakage, Expiry, Contamination.</summary>
public class DamageReason : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}

/// <summary>Reason categories for manual stock adjustments.</summary>
public class AdjustmentReason : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}

public class ExpenseType : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    /// <summary>Expense GL account hit when a voucher of this type is posted.</summary>
    public long? GlAccountId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Bank : AuditableEntity, ICodeNameEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? AccountNo { get; set; }
    public string? Branch { get; set; }
    /// <summary>Cash or bank GL account this bank settles through.</summary>
    public long? GlAccountId { get; set; }
    public bool IsActive { get; set; } = true;
}
