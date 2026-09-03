using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Procurement;

public record SupplierReturnListDto(
    long Id,
    string ReturnNo,
    DateOnly ReturnDate,
    long SupplierId,
    string SupplierName,
    long? GrnId,
    string? GrnNo,
    decimal NetTotal,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime CreatedOn);

public record SupplierReturnDetailDto(
    long Id,
    string ReturnNo,
    DateOnly ReturnDate,
    long SupplierId,
    string SupplierName,
    long? GrnId,
    string? GrnNo,
    string? Reason,
    string? DebitNoteNo,
    string? Remarks,
    decimal SubTotal,
    decimal TaxAmount,
    decimal NetTotal,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime? PostedOn,
    long? JournalEntryId,
    string? CancelReason,
    IReadOnlyList<SupplierReturnLineDto> Lines,
    ApprovalStatusDto? Approval);

public record SupplierReturnLineDto(
    long Id,
    int LineNo,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    long? GrnLineId,
    decimal Quantity,
    decimal UnitCost,
    decimal TaxAmount,
    decimal LineTotal,
    string? Remarks);

public record SaveSupplierReturnRequest(
    DateOnly ReturnDate,
    long SupplierId,
    long? GrnId,
    string? Reason,
    string? DebitNoteNo,
    string? Remarks,
    IReadOnlyList<SaveSupplierReturnLineRequest> Lines);

public record SaveSupplierReturnLineRequest(
    long ItemId,
    /// <summary>Supplies the original receipt cost, so the return credits exactly what was charged.</summary>
    long? GrnLineId,
    decimal Quantity,
    decimal UnitCost,
    decimal TaxAmount,
    string? Remarks);

public class SupplierReturnQuery : DocumentQueryParameters
{
    public long? SupplierId { get; set; }
    public long? GrnId { get; set; }
}

public record DamageNoteListDto(
    long Id,
    string DamageNoteNo,
    DateOnly DamageDate,
    long DamageReasonId,
    string DamageReasonName,
    string? SupplierName,
    decimal TotalValue,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime CreatedOn);

public record DamageNoteDetailDto(
    long Id,
    string DamageNoteNo,
    DateOnly DamageDate,
    long DamageReasonId,
    string DamageReasonName,
    long? GrnId,
    string? GrnNo,
    long? SupplierId,
    string? SupplierName,
    string? ReportedBy,
    string? Remarks,
    decimal TotalValue,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime? PostedOn,
    long? JournalEntryId,
    string? CancelReason,
    IReadOnlyList<DamageNoteLineDto> Lines,
    ApprovalStatusDto? Approval);

public record DamageNoteLineDto(
    long Id,
    int LineNo,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal Quantity,
    decimal UnitCost,
    decimal LineTotal,
    /// <summary>Current stock, shown while entering so the user cannot write off more than exists.</summary>
    decimal AvailableQuantity,
    string? BatchNo,
    string? Remarks);

public record SaveDamageNoteRequest(
    DateOnly DamageDate,
    long DamageReasonId,
    long? GrnId,
    long? SupplierId,
    string? ReportedBy,
    string? Remarks,
    IReadOnlyList<SaveDamageNoteLineRequest> Lines);

public record SaveDamageNoteLineRequest(
    long ItemId,
    decimal Quantity,
    string? BatchNo,
    string? Remarks);

public class DamageNoteQuery : DocumentQueryParameters
{
    public long? DamageReasonId { get; set; }
}
