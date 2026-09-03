namespace AquaErp.Application.Dtos.Reports;

/// <summary>Date window every report is run over.</summary>
public record ReportPeriodRequest(DateOnly FromDate, DateOnly ToDate);

// ---------- Profit and loss ----------

/// <summary>
/// Built from posted journal lines, grouped by account. Comparative figures for the preceding
/// window of equal length come back alongside, so a month reads against the month before it
/// without the caller running the report twice.
/// </summary>
public record ProfitAndLossDto(
    DateOnly FromDate,
    DateOnly ToDate,
    IReadOnlyList<ProfitAndLossSectionDto> Sections,
    decimal Revenue,
    decimal CostOfSales,
    decimal GrossProfit,
    decimal GrossProfitPercent,
    decimal OperatingExpenses,
    decimal NetProfit,
    decimal NetProfitPercent,
    decimal ComparativeRevenue,
    decimal ComparativeNetProfit);

public record ProfitAndLossSectionDto(
    string Title,
    IReadOnlyList<ProfitAndLossLineDto> Lines,
    decimal Total,
    decimal ComparativeTotal);

public record ProfitAndLossLineDto(
    long AccountId,
    string AccountCode,
    string AccountName,
    decimal Amount,
    decimal ComparativeAmount,
    /// <summary>Share of the section total, so the biggest movers are obvious without a chart.</summary>
    decimal PercentOfSection);

// ---------- Trial balance ----------

public record TrialBalanceDto(
    DateOnly AsAtDate,
    IReadOnlyList<TrialBalanceRowDto> Rows,
    decimal TotalDebit,
    decimal TotalCredit,
    bool IsBalanced);

public record TrialBalanceRowDto(
    long AccountId,
    string AccountCode,
    string AccountName,
    int AccountType,
    string AccountTypeName,
    decimal OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal ClosingDebit,
    decimal ClosingCredit);

// ---------- Item movement ----------

/// <summary>
/// Opening, in, out and closing per item for the window, with the individual movements
/// available underneath. Opening is read from the running balance stamped on the last ledger
/// row before the window, so it costs one row rather than a sum over all history.
/// </summary>
public record ItemMovementReportDto(
    DateOnly FromDate,
    DateOnly ToDate,
    IReadOnlyList<ItemMovementRowDto> Rows,
    decimal TotalInValue,
    decimal TotalOutValue,
    decimal ClosingValue);

public record ItemMovementRowDto(
    long ItemId,
    string ItemCode,
    string ItemName,
    string? CategoryName,
    string UnitName,
    decimal OpeningQuantity,
    decimal OpeningValue,
    decimal InQuantity,
    decimal InValue,
    decimal OutQuantity,
    decimal OutValue,
    decimal ClosingQuantity,
    decimal ClosingValue,
    decimal AverageCost,
    IReadOnlyList<ItemMovementDetailDto> Movements);

public record ItemMovementDetailDto(
    DateTime MovementDate,
    string MovementTypeName,
    string SourceDocumentNo,
    decimal QuantityIn,
    decimal QuantityOut,
    decimal UnitCost,
    decimal BalanceQuantity);

public record ItemMovementRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    long? ItemId,
    long? CategoryId,
    int? ItemType,
    /// <summary>Includes the individual movements under each item rather than totals alone.</summary>
    bool IncludeDetails);

// ---------- Purchase order and GRN summary ----------

public record PoGrnSummaryDto(
    DateOnly FromDate,
    DateOnly ToDate,
    PoGrnTotalsDto Totals,
    IReadOnlyList<PoGrnSupplierRowDto> BySupplier,
    IReadOnlyList<PoGrnDocumentRowDto> Documents);

public record PoGrnTotalsDto(
    int PurchaseOrderCount,
    decimal PurchaseOrderValue,
    int GrnCount,
    decimal GrnValue,
    int DirectGrnCount,
    decimal DirectGrnValue,
    int SupplierReturnCount,
    decimal SupplierReturnValue,
    /// <summary>Ordered value not yet received, which is the open commitment to suppliers.</summary>
    decimal PendingOrderValue,
    decimal NetReceiptValue);

public record PoGrnSupplierRowDto(
    long SupplierId,
    string SupplierCode,
    string SupplierName,
    int PurchaseOrderCount,
    decimal PurchaseOrderValue,
    int GrnCount,
    decimal GrnValue,
    decimal ReturnValue,
    decimal NetValue,
    /// <summary>Share of ordered value actually received, a rough delivery reliability measure.</summary>
    decimal FulfilmentPercent);

public record PoGrnDocumentRowDto(
    string DocumentType,
    long DocumentId,
    string DocumentNo,
    DateOnly DocumentDate,
    string SupplierName,
    string? ReferenceNo,
    decimal NetTotal,
    string Status);

public record PoGrnSummaryRequest(
    DateOnly FromDate,
    DateOnly ToDate,
    long? SupplierId,
    bool IncludeDocuments);

// ---------- Salary summary ----------

public record SalarySummaryDto(
    int Year,
    int Month,
    string PeriodName,
    string Status,
    SalarySummaryTotalsDto Totals,
    IReadOnlyList<SalaryDepartmentRowDto> ByDepartment,
    IReadOnlyList<SalaryEmployeeRowDto> Employees);

public record SalarySummaryTotalsDto(
    int EmployeeCount,
    decimal TotalEarnedBasic,
    decimal TotalOvertime,
    decimal TotalAllowances,
    decimal TotalGross,
    decimal TotalEpfEmployee,
    decimal TotalEpfEmployer,
    decimal TotalEtfEmployer,
    decimal TotalOtherDeductions,
    decimal TotalNet,
    /// <summary>Gross plus employer contributions: the figure that reaches the profit and loss.</summary>
    decimal TotalEmployerCost,
    decimal TotalPaid,
    decimal TotalOutstanding);

public record SalaryDepartmentRowDto(
    long? DepartmentId,
    string DepartmentName,
    int EmployeeCount,
    decimal TotalGross,
    decimal TotalNet,
    decimal TotalEmployerCost);

public record SalaryEmployeeRowDto(
    long EmployeeId,
    string EmployeeCode,
    string EmployeeName,
    string? DepartmentName,
    string? DesignationName,
    int DaysWorked,
    decimal OvertimeHours,
    decimal EarnedBasic,
    decimal OvertimeAmount,
    decimal Allowances,
    decimal GrossSalary,
    decimal EpfEmployee,
    decimal EpfEmployer,
    decimal EtfEmployer,
    decimal OtherDeductions,
    decimal NetSalary,
    decimal PaidAmount,
    decimal Outstanding);

// ---------- Stock valuation ----------

public record StockValuationDto(
    DateOnly AsAtDate,
    IReadOnlyList<StockValuationRowDto> Rows,
    decimal TotalValue,
    IReadOnlyList<StockValuationCategoryDto> ByCategory);

public record StockValuationRowDto(
    long ItemId,
    string ItemCode,
    string ItemName,
    string? CategoryName,
    string UnitName,
    decimal Quantity,
    decimal AverageCost,
    decimal Value,
    decimal PercentOfTotal);

public record StockValuationCategoryDto(
    string CategoryName,
    int ItemCount,
    decimal Value,
    decimal PercentOfTotal);

// ---------- Dashboard ----------

public record DashboardDto(
    decimal StockValue,
    int LowStockItems,
    int PendingApprovals,
    int OpenPurchaseOrders,
    decimal OpenPurchaseOrderValue,
    decimal MonthRevenue,
    decimal MonthPurchases,
    decimal MonthExpenses,
    decimal MonthNetProfit,
    decimal PayableOutstanding,
    decimal ReceivableOutstanding,
    int StaffPresentToday,
    int StaffTotal,
    IReadOnlyList<DashboardTrendPointDto> RevenueTrend,
    IReadOnlyList<DashboardAlertDto> Alerts);

public record DashboardTrendPointDto(string Label, decimal Revenue, decimal Cost);

public record DashboardAlertDto(string Severity, string Title, string Message, string? Route);
