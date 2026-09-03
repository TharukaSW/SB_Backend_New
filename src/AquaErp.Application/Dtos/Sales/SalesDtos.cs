using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Sales;

public record SalesOrderListDto(
    long Id,
    string OrderNo,
    DateOnly OrderDate,
    long CustomerId,
    string CustomerName,
    string? RouteName,
    DateOnly? RequiredDate,
    decimal NetTotal,
    int Status,
    string StatusName,
    decimal DispatchedPercent,
    DateTime CreatedOn);

public record SalesOrderDetailDto(
    long Id,
    string OrderNo,
    DateOnly OrderDate,
    long CustomerId,
    string CustomerName,
    DateOnly? RequiredDate,
    string? CustomerReferenceNo,
    string? Remarks,
    decimal SubTotal,
    decimal DiscountAmount,
    decimal TaxAmount,
    decimal NetTotal,
    int ContainersReceived,
    int ContainersIssued,
    decimal ContainerDeposit,
    int Status,
    string StatusName,
    string? CancelReason,
    IReadOnlyList<SalesOrderLineDto> Lines,
    ApprovalStatusDto? Approval);

public record SalesOrderLineDto(
    long Id,
    int LineNo,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal Quantity,
    decimal DispatchedQuantity,
    decimal PendingQuantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    decimal DiscountAmount,
    long? TaxCodeId,
    decimal TaxPercent,
    decimal TaxAmount,
    decimal LineTotal,
    /// <summary>Free stock right now, so the entry screen can warn before the order is taken.</summary>
    decimal AvailableQuantity);

public record SaveSalesOrderRequest(
    DateOnly OrderDate,
    long CustomerId,
    DateOnly? RequiredDate,
    string? CustomerReferenceNo,
    string? Remarks,
    int ContainersReceived,
    int ContainersIssued,
    decimal ContainerDeposit,
    IReadOnlyList<SaveSalesOrderLineRequest> Lines);

public record SaveSalesOrderLineRequest(
    long ItemId,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountPercent,
    long? TaxCodeId);

public class SalesOrderQuery : DocumentQueryParameters
{
    public long? CustomerId { get; set; }
    public string? RouteName { get; set; }
}

public record DispatchListDto(
    long Id,
    string DispatchNo,
    DateOnly DispatchDate,
    long SalesOrderId,
    string OrderNo,
    long CustomerId,
    string CustomerName,
    string? VehicleNo,
    string? RouteName,
    decimal TotalValue,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime CreatedOn);

public record DispatchDetailDto(
    long Id,
    string DispatchNo,
    DateOnly DispatchDate,
    long SalesOrderId,
    string OrderNo,
    long CustomerId,
    string CustomerName,
    string? VehicleNo,
    string? DriverName,
    string? RouteName,
    string? Remarks,
    decimal TotalValue,
    decimal TotalCost,
    int ContainersIssued,
    int ContainersReturned,
    int Status,
    string StatusName,
    bool IsPosted,
    DateTime? PostedOn,
    long? JournalEntryId,
    string? CancelReason,
    IReadOnlyList<DispatchLineDto> Lines,
    ApprovalStatusDto? Approval);

public record DispatchLineDto(
    long Id,
    int LineNo,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    long? SalesOrderLineId,
    decimal Quantity,
    decimal UnitPrice,
    decimal LineTotal,
    decimal UnitCost,
    decimal LineCost,
    string? BatchNo);

public record SaveDispatchRequest(
    DateOnly DispatchDate,
    long SalesOrderId,
    string? VehicleNo,
    string? DriverName,
    string? RouteName,
    string? Remarks,
    int ContainersIssued,
    int ContainersReturned,
    IReadOnlyList<SaveDispatchLineRequest> Lines);

public record SaveDispatchLineRequest(
    long ItemId,
    long? SalesOrderLineId,
    decimal Quantity,
    decimal UnitPrice,
    string? BatchNo);

public class DispatchQuery : DocumentQueryParameters
{
    public long? CustomerId { get; set; }
    public long? SalesOrderId { get; set; }
    public string? RouteName { get; set; }
}

/// <summary>Order lines still awaiting delivery, used to populate a dispatch note.</summary>
public record PendingOrderLineDto(
    long SalesOrderId,
    string OrderNo,
    DateOnly OrderDate,
    long SalesOrderLineId,
    long ItemId,
    string ItemCode,
    string ItemName,
    string UnitName,
    decimal OrderedQuantity,
    decimal DispatchedQuantity,
    decimal PendingQuantity,
    decimal UnitPrice,
    decimal AvailableQuantity);
