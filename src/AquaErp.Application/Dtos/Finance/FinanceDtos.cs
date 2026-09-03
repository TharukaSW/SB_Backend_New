using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;

namespace AquaErp.Application.Dtos.Finance;

public record InvoiceListDto(
    long Id,
    string InvoiceNo,
    int InvoiceType,
    string InvoiceTypeName,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    string PartyName,
    string? ExternalInvoiceNo,
    string? SourceDocumentNo,
    decimal NetTotal,
    decimal PaidAmount,
    decimal OutstandingAmount,
    int MatchStatus,
    string MatchStatusName,
    int Status,
    string StatusName,
    /// <summary>Days past the due date; zero when not yet due. Drives the ageing highlight.</summary>
    int DaysOverdue);

public record InvoiceDetailDto(
    long Id,
    string InvoiceNo,
    int InvoiceType,
    string InvoiceTypeName,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    int PartyType,
    long PartyId,
    string PartyName,
    string? ExternalInvoiceNo,
    int? SourceTransactionType,
    long? SourceDocumentId,
    string? SourceDocumentNo,
    decimal SubTotal,
    decimal DiscountAmount,
    decimal TaxAmount,
    decimal NetTotal,
    decimal PaidAmount,
    decimal OutstandingAmount,
    int MatchStatus,
    string MatchStatusName,
    decimal MatchVariance,
    string? MatchRemarks,
    int Status,
    string StatusName,
    bool IsPosted,
    long? JournalEntryId,
    string? Remarks,
    IReadOnlyList<InvoiceLineDto> Lines,
    IReadOnlyList<InvoiceAllocationDto> Allocations);

public record InvoiceLineDto(
    long Id,
    int LineNo,
    long? ItemId,
    string? ItemCode,
    string Description,
    decimal Quantity,
    decimal UnitPrice,
    decimal DiscountAmount,
    decimal TaxAmount,
    decimal LineTotal);

public record InvoiceAllocationDto(
    long PaymentId,
    string PaymentNo,
    DateOnly PaymentDate,
    decimal Amount);

/// <summary>Raises a purchase invoice from a GRN, matching value against the receipt.</summary>
public record CreatePurchaseInvoiceRequest(
    long GrnId,
    string ExternalInvoiceNo,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    /// <summary>What the supplier actually billed, which may differ from the receipt value.</summary>
    decimal InvoicedAmount,
    string? Remarks);

/// <summary>Raises a sales invoice from a dispatch.</summary>
public record CreateSalesInvoiceRequest(
    long DispatchId,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    string? Remarks);

public record MatchInvoiceRequest(bool Accept, string? Remarks);

public class InvoiceQuery : DocumentQueryParameters
{
    public int? InvoiceType { get; set; }
    public long? PartyId { get; set; }
    public int? MatchStatus { get; set; }
    /// <summary>Restricts to invoices with something still outstanding.</summary>
    public bool? UnpaidOnly { get; set; }
    public bool? OverdueOnly { get; set; }
}

public record PaymentListDto(
    long Id,
    string PaymentNo,
    DateOnly PaymentDate,
    bool IsReceipt,
    string PartyName,
    decimal Amount,
    decimal UnallocatedAmount,
    int Method,
    string MethodName,
    string? ReferenceNo,
    int Status,
    string StatusName,
    bool IsPosted);

public record PaymentDetailDto(
    long Id,
    string PaymentNo,
    DateOnly PaymentDate,
    bool IsReceipt,
    int PartyType,
    long PartyId,
    string PartyName,
    decimal Amount,
    decimal UnallocatedAmount,
    int Method,
    string MethodName,
    long? BankId,
    string? BankName,
    string? ReferenceNo,
    string? ChequeNo,
    DateOnly? ChequeDate,
    string? Remarks,
    int Status,
    string StatusName,
    bool IsPosted,
    long? JournalEntryId,
    IReadOnlyList<PaymentAllocationDto> Allocations);

public record PaymentAllocationDto(
    long InvoiceId,
    string InvoiceNo,
    DateOnly InvoiceDate,
    decimal InvoiceTotal,
    decimal Amount);

public record SavePaymentRequest(
    DateOnly PaymentDate,
    bool IsReceipt,
    int PartyType,
    long PartyId,
    decimal Amount,
    int Method,
    long? BankId,
    string? ReferenceNo,
    string? ChequeNo,
    DateOnly? ChequeDate,
    string? Remarks,
    /// <summary>Invoices to settle. Anything unallocated stays on account.</summary>
    IReadOnlyList<AllocateEntry> Allocations);

public record AllocateEntry(long InvoiceId, decimal Amount);

public class PaymentQuery : DocumentQueryParameters
{
    public bool? IsReceipt { get; set; }
    public int? PartyType { get; set; }
    public long? PartyId { get; set; }
    public int? Method { get; set; }
}

/// <summary>Invoices a party still owes, used to build a payment allocation.</summary>
public record OutstandingInvoiceDto(
    long InvoiceId,
    string InvoiceNo,
    DateOnly InvoiceDate,
    DateOnly? DueDate,
    decimal NetTotal,
    decimal PaidAmount,
    decimal OutstandingAmount,
    int DaysOverdue);

public record ExpenseListDto(
    long Id,
    string ExpenseNo,
    DateOnly ExpenseDate,
    long ExpenseTypeId,
    string ExpenseTypeName,
    string? PaidTo,
    decimal NetTotal,
    int Method,
    string MethodName,
    int Status,
    string StatusName,
    bool IsPosted);

public record ExpenseDetailDto(
    long Id,
    string ExpenseNo,
    DateOnly ExpenseDate,
    long ExpenseTypeId,
    string ExpenseTypeName,
    string? PaidTo,
    decimal Amount,
    decimal TaxAmount,
    decimal NetTotal,
    int Method,
    string MethodName,
    long? BankId,
    string? BankName,
    string? ReferenceNo,
    string? BillNo,
    string? Remarks,
    int Status,
    string StatusName,
    bool IsPosted,
    long? JournalEntryId,
    ApprovalStatusDto? Approval);

public record SaveExpenseRequest(
    DateOnly ExpenseDate,
    long ExpenseTypeId,
    string? PaidTo,
    decimal Amount,
    decimal TaxAmount,
    int Method,
    long? BankId,
    string? ReferenceNo,
    string? BillNo,
    string? Remarks);

public class ExpenseQuery : DocumentQueryParameters
{
    public long? ExpenseTypeId { get; set; }
    public int? Method { get; set; }
}
