using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Procurement;

public record GrnListDto(
    long Id,
    string GrnNo,
    DateOnly GrnDate,
    bool IsDirect,
    long SupplierId,
    string SupplierName,
    long? PurchaseOrderId,
    string? PoNo,
    string? SupplierInvoiceNo,
    decimal NetTotal,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime CreatedOn);

public record GrnDetailDto(
    long Id,
    string GrnNo,
    DateOnly GrnDate,
    bool IsDirect,
    long SupplierId,
    string SupplierName,
    long? PurchaseOrderId,
    string? PoNo,
    string? SupplierInvoiceNo,
    DateOnly? SupplierInvoiceDate,
    string? DeliveryNoteNo,
    string? VehicleNo,
    string? Remarks,
    decimal SubTotal,
    decimal DiscountAmount,
    decimal TaxAmount,
    decimal OtherCharges,
    decimal NetTotal,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime? PostedOn,
    long? JournalEntryId,
    string? CancelReason,
    IReadOnlyList<GrnLineDto> Lines,
    ApprovalStatusDto? Approval);

public record GrnLineDto(
    long Id,
    int LineNo,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    long? PurchaseOrderLineId,
    decimal OrderedQuantity,
    decimal ReceivedQuantity,
    decimal FreeQuantity,
    decimal ReturnedQuantity,
    decimal ReturnableQuantity,
    decimal UnitCost,
    decimal DiscountPercent,
    decimal DiscountAmount,
    long? TaxCodeId,
    decimal TaxPercent,
    decimal TaxAmount,
    decimal LineTotal,
    string? BatchNo,
    DateOnly? ExpiryDate,
    string? Remarks);

public record SaveGrnRequest(
    DateOnly GrnDate,
    long SupplierId,
    /// <summary>Null makes this a direct GRN, which captures its own costs.</summary>
    long? PurchaseOrderId,
    bool IsDirect,
    string? SupplierInvoiceNo,
    DateOnly? SupplierInvoiceDate,
    string? DeliveryNoteNo,
    string? VehicleNo,
    string? Remarks,
    decimal OtherCharges,
    IReadOnlyList<SaveGrnLineRequest> Lines);

public record SaveGrnLineRequest(
    long ItemId,
    long? PurchaseOrderLineId,
    decimal ReceivedQuantity,
    decimal FreeQuantity,
    decimal UnitCost,
    decimal DiscountPercent,
    long? TaxCodeId,
    string? BatchNo,
    DateOnly? ExpiryDate,
    string? Remarks);

public class GrnQuery : DocumentQueryParameters
{
    public long? SupplierId { get; set; }
    public bool? IsDirect { get; set; }
    public long? PurchaseOrderId { get; set; }
}

/// <summary>Receipt lines still available to return, used to populate the supplier return screen.</summary>
public record ReturnableGrnLineDto(
    long GrnId,
    string GrnNo,
    DateOnly GrnDate,
    long GrnLineId,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal ReceivedQuantity,
    decimal ReturnedQuantity,
    decimal ReturnableQuantity,
    decimal UnitCost,
    string? BatchNo);
