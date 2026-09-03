using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Masters;

// ---------- Item ----------

public record ItemListDto(
    long Id,
    string ItemCode,
    string ItemName,
    int ItemType,
    string ItemTypeName,
    string? CategoryName,
    string UnitName,
    bool IsProductionItem,
    bool IsSellable,
    bool IsPurchasable,
    bool IsStockItem,
    decimal ReorderLevel,
    decimal StandardCost,
    decimal SellingPrice,
    decimal QuantityOnHand,
    decimal AverageCost,
    bool IsActive);

public record ItemDetailDto(
    long Id,
    string ItemCode,
    string ItemName,
    string? Description,
    int ItemType,
    bool IsProductionItem,
    bool IsSellable,
    bool IsPurchasable,
    bool IsStockItem,
    long? CategoryId,
    string? CategoryName,
    long UnitId,
    string UnitName,
    long? TaxCodeId,
    string? TaxCodeName,
    decimal ReorderLevel,
    decimal StandardCost,
    decimal SellingPrice,
    decimal? VolumeLitres,
    bool IsReturnableContainer,
    string? Barcode,
    bool IsActive,
    decimal QuantityOnHand,
    decimal AverageCost,
    decimal StockValue);

public record SaveItemRequest(
    string ItemCode,
    string ItemName,
    string? Description,
    int ItemType,
    /// <summary>Marks the item as usable in production, as a component or as an output.</summary>
    bool IsProductionItem,
    bool IsSellable,
    bool IsPurchasable,
    bool IsStockItem,
    long? CategoryId,
    long UnitId,
    long? TaxCodeId,
    decimal ReorderLevel,
    decimal StandardCost,
    decimal SellingPrice,
    decimal? VolumeLitres,
    bool IsReturnableContainer,
    string? Barcode,
    bool IsActive);

public class ItemQuery : QueryParameters
{
    public int? ItemType { get; set; }
    public long? CategoryId { get; set; }
    public bool? IsProductionItem { get; set; }
    public bool? IsSellable { get; set; }
    public bool? IsPurchasable { get; set; }
    /// <summary>Restricts to items at or below their reorder level, for the low stock view.</summary>
    public bool? BelowReorderLevel { get; set; }
}

// ---------- Supplier ----------

public record SupplierListDto(
    long Id,
    string SupplierCode,
    string SupplierName,
    string? ContactPerson,
    string? Phone,
    string? Email,
    string? PaymentTermName,
    decimal CreditLimit,
    int CreditDays,
    decimal OutstandingBalance,
    bool IsActive);

public record SupplierDetailDto(
    long Id,
    string SupplierCode,
    string SupplierName,
    string? ContactPerson,
    string? Phone,
    string? Mobile,
    string? Email,
    string? Address,
    string? TaxNo,
    string? BusinessRegNo,
    long? PaymentTermId,
    string? PaymentTermName,
    decimal CreditLimit,
    int CreditDays,
    string? BankName,
    string? BankAccountNo,
    bool IsActive,
    decimal OutstandingBalance,
    IReadOnlyList<PartyItemPriceDto> ItemPrices);

public record SaveSupplierRequest(
    string SupplierCode,
    string SupplierName,
    string? ContactPerson,
    string? Phone,
    string? Mobile,
    string? Email,
    string? Address,
    string? TaxNo,
    string? BusinessRegNo,
    long? PaymentTermId,
    decimal CreditLimit,
    int CreditDays,
    string? BankName,
    string? BankAccountNo,
    bool IsActive);

// ---------- Customer ----------

public record CustomerListDto(
    long Id,
    string CustomerCode,
    string CustomerName,
    string? ContactPerson,
    string? Phone,
    string? RouteName,
    decimal CreditLimit,
    int CreditDays,
    int ContainerBalance,
    decimal OutstandingBalance,
    bool IsActive);

public record CustomerDetailDto(
    long Id,
    string CustomerCode,
    string CustomerName,
    string? ContactPerson,
    string? Phone,
    string? Mobile,
    string? Email,
    string? Address,
    string? DeliveryAddress,
    string? TaxNo,
    string? RouteName,
    long? PaymentTermId,
    string? PaymentTermName,
    decimal CreditLimit,
    int CreditDays,
    int ContainerBalance,
    bool IsActive,
    decimal OutstandingBalance,
    IReadOnlyList<PartyItemPriceDto> ItemPrices);

public record SaveCustomerRequest(
    string CustomerCode,
    string CustomerName,
    string? ContactPerson,
    string? Phone,
    string? Mobile,
    string? Email,
    string? Address,
    string? DeliveryAddress,
    string? TaxNo,
    string? RouteName,
    long? PaymentTermId,
    decimal CreditLimit,
    int CreditDays,
    bool IsActive);

/// <summary>Effective dated agreed price, shared by supplier and customer price lists.</summary>
public record PartyItemPriceDto(
    long Id,
    long ItemId,
    string ItemCode,
    string ItemName,
    decimal UnitPrice,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive);

public record SavePartyItemPriceRequest(
    long ItemId,
    decimal UnitPrice,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    bool IsActive);

// ---------- Simple lookups ----------

/// <summary>
/// Shared shape for every code and name master. One request type and one service cover
/// units, categories, departments, designations, damage reasons and the rest.
/// </summary>
public record LookupListDto(
    long Id,
    string Code,
    string Name,
    bool IsActive,
    /// <summary>Type specific extra, for example a tax rate or a credit day count.</summary>
    decimal? Value,
    long? RelatedId,
    string? RelatedName);

public record SaveLookupRequest(
    string Code,
    string Name,
    bool IsActive,
    decimal? Value,
    long? RelatedId);

public record CompanyDto(
    long Id,
    string Name,
    string? RegistrationNo,
    string? TaxNo,
    string? Address,
    string? Phone,
    string? Email,
    string CurrencyCode,
    string CurrencySymbol,
    bool PostToGl,
    bool BlockOnMissingGlMapping,
    int StandardWorkHoursPerDay);

public record SaveCompanyRequest(
    string Name,
    string? RegistrationNo,
    string? TaxNo,
    string? Address,
    string? Phone,
    string? Email,
    string CurrencyCode,
    string CurrencySymbol,
    bool PostToGl,
    bool BlockOnMissingGlMapping,
    int StandardWorkHoursPerDay);

public record DocumentNumberSetupDto(
    long Id,
    int TransactionType,
    string TransactionName,
    string Prefix,
    long NextNumber,
    int NumberLength,
    bool IncludeYear,
    string? Separator,
    /// <summary>What the next document number will look like, so the effect of a change is obvious.</summary>
    string Preview);

public record SaveDocumentNumberSetupRequest(
    string Prefix,
    long NextNumber,
    int NumberLength,
    bool IncludeYear,
    string? Separator);
