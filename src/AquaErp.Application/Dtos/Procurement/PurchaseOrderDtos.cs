using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Procurement;

public record PurchaseOrderListDto(
    long Id,
    string PoNo,
    DateOnly PoDate,
    bool IsDirect,
    long SupplierId,
    string SupplierName,
    DateOnly? ExpectedDeliveryDate,
    decimal NetTotal,
    int Status,
    string StatusName,
    /// <summary>Share of ordered quantity already received, so a list row shows progress at a glance.</summary>
    decimal ReceivedPercent,
    DateTime CreatedOn);

public record PurchaseOrderDetailDto(
    long Id,
    string PoNo,
    DateOnly PoDate,
    bool IsDirect,
    long SupplierId,
    string SupplierName,
    string? SupplierReferenceNo,
    DateOnly? ExpectedDeliveryDate,
    long? PaymentTermId,
    string? PaymentTermName,
    string? Remarks,
    decimal SubTotal,
    decimal DiscountAmount,
    decimal TaxAmount,
    decimal OtherCharges,
    decimal NetTotal,
    int Status,
    string StatusName,
    DateTime? SubmittedOn,
    DateTime? ApprovedOn,
    string? CancelReason,
    IReadOnlyList<PurchaseOrderLineDto> Lines,
    ApprovalStatusDto? Approval);

public record PurchaseOrderLineDto(
    long Id,
    int LineNo,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal Quantity,
    decimal ReceivedQuantity,
    decimal PendingQuantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    decimal DiscountAmount,
    long? TaxCodeId,
    decimal TaxPercent,
    decimal TaxAmount,
    decimal LineTotal,
    string? Remarks);

public record SavePurchaseOrderRequest(
    DateOnly PoDate,
    long SupplierId,
    bool IsDirect,
    string? SupplierReferenceNo,
    DateOnly? ExpectedDeliveryDate,
    long? PaymentTermId,
    string? Remarks,
    decimal OtherCharges,
    IReadOnlyList<SavePurchaseOrderLineRequest> Lines);

public record SavePurchaseOrderLineRequest(
    long ItemId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    long? TaxCodeId,
    string? Remarks);

/// <summary>Open order lines a GRN can be raised against, used to populate the receipt screen.</summary>
public record PendingPoLineDto(
    long PurchaseOrderId,
    string PoNo,
    DateOnly PoDate,
    long PurchaseOrderLineId,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal OrderedQuantity,
    decimal ReceivedQuantity,
    decimal PendingQuantity,
    decimal UnitPrice,
    long? TaxCodeId,
    decimal TaxPercent);

public class PurchaseOrderQuery : DocumentQueryParameters
{
    public long? SupplierId { get; set; }
    /// <summary>Null returns both flows, true only direct orders, false only regular ones.</summary>
    public bool? IsDirect { get; set; }
}
