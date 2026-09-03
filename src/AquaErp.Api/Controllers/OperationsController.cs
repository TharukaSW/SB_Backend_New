using AquaErp.Api.Common;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Accounting;
using AquaErp.Application.Dtos.Inventory;
using AquaErp.Application.Dtos.Reports;
using AquaErp.Application.Services.Accounting;
using AquaErp.Application.Services.Inventory;
using AquaErp.Application.Services.Reports;
using AquaErp.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaErp.Api.Controllers;

[ApiController]
[Route("api/inventory")]
[Authorize]
public sealed class InventoryController(
    IInventoryService inventory,
    IStockAdjustmentService adjustments) : ControllerBase
{
    [HttpGet("balances")]
    [RequirePermission("STOCK_BALANCE")]
    public async Task<IActionResult> Balances([FromQuery] StockBalanceQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await inventory.GetBalancesAsync(query, ct)));

    [HttpGet("ledger")]
    [RequirePermission("STOCK_LEDGER")]
    public async Task<IActionResult> Ledger([FromQuery] StockLedgerQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await inventory.GetLedgerAsync(query, ct)));

    [HttpGet("adjustments")]
    [RequirePermission("STOCK_ADJUSTMENT")]
    public async Task<IActionResult> GetAdjustments(
        [FromQuery] StockAdjustmentQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await adjustments.GetPagedAsync(query, ct)));

    [HttpGet("adjustments/{id:long}")]
    [RequirePermission("STOCK_ADJUSTMENT")]
    public async Task<IActionResult> GetAdjustment(long id, CancellationToken ct)
    {
        var adjustment = await adjustments.GetByIdAsync(id, ct);
        return adjustment is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Stock adjustment not found."))
            : Ok(ApiResponse<StockAdjustmentDetailDto>.Ok(adjustment));
    }

    [HttpPost("adjustments")]
    [RequirePermission("STOCK_ADJUSTMENT", FormAction.Insert)]
    public async Task<IActionResult> CreateAdjustment(SaveStockAdjustmentRequest request, CancellationToken ct)
        => (await adjustments.CreateAsync(request, ct)).ToActionResult("Stock adjustment created.");

    [HttpPut("adjustments/{id:long}")]
    [RequirePermission("STOCK_ADJUSTMENT", FormAction.Modify)]
    public async Task<IActionResult> UpdateAdjustment(
        long id, SaveStockAdjustmentRequest request, CancellationToken ct)
        => (await adjustments.UpdateAsync(id, request, ct)).ToActionResult("Stock adjustment updated.");

    [HttpDelete("adjustments/{id:long}")]
    [RequirePermission("STOCK_ADJUSTMENT", FormAction.Delete)]
    public async Task<IActionResult> DeleteAdjustment(long id, CancellationToken ct)
        => (await adjustments.DeleteAsync(id, ct)).ToActionResult("Stock adjustment deleted.");

    [HttpPost("adjustments/{id:long}/submit")]
    [RequirePermission("STOCK_ADJUSTMENT", FormAction.Modify)]
    public async Task<IActionResult> SubmitAdjustment(long id, CancellationToken ct)
        => (await adjustments.SubmitAsync(id, ct)).ToActionResult("Stock adjustment submitted.");

    [HttpPost("adjustments/{id:long}/approve")]
    [RequirePermission("STOCK_ADJUSTMENT", FormAction.Approve)]
    public async Task<IActionResult> ApproveAdjustment(
        long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await adjustments.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("adjustments/{id:long}/reject")]
    [RequirePermission("STOCK_ADJUSTMENT", FormAction.Approve)]
    public async Task<IActionResult> RejectAdjustment(
        long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await adjustments.RejectAsync(id, request.Remarks ?? string.Empty, ct))
            .ToActionResult("Stock adjustment rejected.");
}

[ApiController]
[Route("api/accounting")]
[Authorize]
public sealed class AccountingController(
    IChartOfAccountService accounts,
    IGlMappingService mappings,
    IFiscalPeriodService periods,
    IJournalService journals) : ControllerBase
{
    [HttpGet("accounts/tree")]
    [RequirePermission("CHART_OF_ACCOUNTS")]
    public async Task<IActionResult> Tree(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await accounts.GetTreeAsync(ct)));

    [HttpGet("accounts")]
    public async Task<IActionResult> Flat([FromQuery] bool postableOnly, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await accounts.GetFlatAsync(postableOnly, ct)));

    [HttpPost("accounts")]
    [RequirePermission("CHART_OF_ACCOUNTS", FormAction.Insert)]
    public async Task<IActionResult> CreateAccount(SaveChartOfAccountRequest request, CancellationToken ct)
        => (await accounts.CreateAsync(request, ct)).ToActionResult("Account created.");

    [HttpPut("accounts/{id:long}")]
    [RequirePermission("CHART_OF_ACCOUNTS", FormAction.Modify)]
    public async Task<IActionResult> UpdateAccount(
        long id, SaveChartOfAccountRequest request, CancellationToken ct)
        => (await accounts.UpdateAsync(id, request, ct)).ToActionResult("Account updated.");

    [HttpDelete("accounts/{id:long}")]
    [RequirePermission("CHART_OF_ACCOUNTS", FormAction.Delete)]
    public async Task<IActionResult> DeleteAccount(long id, CancellationToken ct)
        => (await accounts.DeleteAsync(id, ct)).ToActionResult("Account deleted.");

    // ---------- General ledger mapping ----------

    [HttpGet("gl-mapping")]
    [RequirePermission("GL_MAPPING")]
    public async Task<IActionResult> GetMappings(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await mappings.GetAllAsync(ct)));

    [HttpPut("gl-mapping")]
    [RequirePermission("GL_MAPPING", FormAction.Modify)]
    public async Task<IActionResult> SaveMappings(SaveGlMappingsRequest request, CancellationToken ct)
        => (await mappings.SaveAsync(request, ct)).ToActionResult("General ledger mapping saved.");

    /// <summary>
    /// Which transaction types can post and which are missing a mapping. This is the screen that
    /// makes a configuration gap visible before anyone tries to save a document against it.
    /// </summary>
    [HttpGet("gl-mapping/readiness")]
    [RequirePermission("GL_MAPPING")]
    public async Task<IActionResult> Readiness(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await mappings.GetReadinessAsync(ct)));

    // ---------- Fiscal periods ----------

    [HttpGet("periods")]
    [RequirePermission("FISCAL_PERIOD")]
    public async Task<IActionResult> GetPeriods([FromQuery] int year, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await periods.GetAsync(year, ct)));

    [HttpPost("periods/{id:long}/close")]
    [RequirePermission("FISCAL_PERIOD", FormAction.Modify)]
    public async Task<IActionResult> ClosePeriod(long id, CancellationToken ct)
        => (await periods.CloseAsync(id, ct)).ToActionResult("Period closed.");

    [HttpPost("periods/{id:long}/reopen")]
    [RequirePermission("FISCAL_PERIOD", FormAction.Modify)]
    public async Task<IActionResult> ReopenPeriod(long id, CancellationToken ct)
        => (await periods.ReopenAsync(id, ct)).ToActionResult("Period reopened.");

    [HttpPost("periods/generate")]
    [RequirePermission("FISCAL_PERIOD", FormAction.Insert)]
    public async Task<IActionResult> GeneratePeriods([FromQuery] int year, CancellationToken ct)
        => (await periods.GenerateYearAsync(year, ct)).ToActionResult();

    // ---------- Journals ----------

    [HttpGet("journals")]
    [RequirePermission("JOURNAL")]
    public async Task<IActionResult> GetJournals([FromQuery] JournalQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await journals.GetPagedAsync(query, ct)));

    [HttpGet("journals/{id:long}")]
    [RequirePermission("JOURNAL")]
    public async Task<IActionResult> GetJournal(long id, CancellationToken ct)
    {
        var journal = await journals.GetByIdAsync(id, ct);
        return journal is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Journal entry not found."))
            : Ok(ApiResponse<JournalEntryDetailDto>.Ok(journal));
    }

    [HttpPost("journals")]
    [RequirePermission("JOURNAL", FormAction.Insert)]
    public async Task<IActionResult> CreateJournal(SaveJournalEntryRequest request, CancellationToken ct)
        => (await journals.CreateAsync(request, ct)).ToActionResult("Journal posted.");

    [HttpPost("journals/{id:long}/reverse")]
    [RequirePermission("JOURNAL", FormAction.Modify)]
    public async Task<IActionResult> ReverseJournal(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await journals.ReverseAsync(id, request.Reason, ct)).ToActionResult("Journal reversed.");
}

[ApiController]
[Route("api/reports")]
[Authorize]
public sealed class ReportsController(
    IFinancialReportService financials,
    IOperationalReportService operations,
    IHrReportService hr) : ControllerBase
{
    [HttpGet("profit-loss")]
    [RequirePermission("RPT_PROFIT_LOSS")]
    public async Task<IActionResult> ProfitAndLoss(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(ApiResponse<ProfitAndLossDto>.Ok(
            await financials.GetProfitAndLossAsync(new ReportPeriodRequest(fromDate, toDate), ct)));

    [HttpGet("trial-balance")]
    [RequirePermission("RPT_TRIAL_BALANCE")]
    public async Task<IActionResult> TrialBalance(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
        => Ok(ApiResponse<TrialBalanceDto>.Ok(
            await financials.GetTrialBalanceAsync(new ReportPeriodRequest(fromDate, toDate), ct)));

    [HttpGet("item-movement")]
    [RequirePermission("RPT_ITEM_MOVEMENT")]
    public async Task<IActionResult> ItemMovement(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] long? itemId, [FromQuery] long? categoryId, [FromQuery] int? itemType,
        [FromQuery] bool includeDetails, CancellationToken ct)
        => Ok(ApiResponse<ItemMovementReportDto>.Ok(await operations.GetItemMovementAsync(
            new ItemMovementRequest(fromDate, toDate, itemId, categoryId, itemType, includeDetails), ct)));

    [HttpGet("po-grn-summary")]
    [RequirePermission("RPT_PO_GRN_SUMMARY")]
    public async Task<IActionResult> PoGrnSummary(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate,
        [FromQuery] long? supplierId, [FromQuery] bool includeDocuments, CancellationToken ct)
        => Ok(ApiResponse<PoGrnSummaryDto>.Ok(await operations.GetPoGrnSummaryAsync(
            new PoGrnSummaryRequest(fromDate, toDate, supplierId, includeDocuments), ct)));

    [HttpGet("salary-summary")]
    [RequirePermission("RPT_SALARY_SUMMARY")]
    public async Task<IActionResult> SalarySummary(
        [FromQuery] int year, [FromQuery] int month, [FromQuery] long? departmentId, CancellationToken ct)
    {
        var summary = await hr.GetSalarySummaryAsync(year, month, departmentId, ct);
        return summary is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND",
                $"No salary has been calculated for {year}-{month:00}."))
            : Ok(ApiResponse<SalarySummaryDto>.Ok(summary));
    }

    [HttpGet("stock-valuation")]
    [RequirePermission("RPT_STOCK_VALUATION")]
    public async Task<IActionResult> StockValuation(
        [FromQuery] DateOnly? asAtDate, [FromQuery] long? categoryId, CancellationToken ct)
        => Ok(ApiResponse<StockValuationDto>.Ok(await operations.GetStockValuationAsync(
            asAtDate ?? DateOnly.FromDateTime(DateTime.Today), categoryId, ct)));
}

/// <summary>The landing page and the approvals inbox, both scoped to the signed in user.</summary>
[ApiController]
[Route("api")]
[Authorize]
public sealed class DashboardController(
    IDashboardService dashboard,
    IApprovalService approvals) : ControllerBase
{
    [HttpGet("dashboard")]
    [RequirePermission("DASHBOARD")]
    public async Task<IActionResult> Get(CancellationToken ct)
        => Ok(ApiResponse<DashboardDto>.Ok(await dashboard.GetAsync(ct)));

    /// <summary>Documents currently sitting with this user, across every transaction type.</summary>
    [HttpGet("approvals/pending")]
    [RequirePermission("APPROVAL_INBOX")]
    public async Task<IActionResult> Pending(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await approvals.GetPendingForCurrentUserAsync(ct)));

    [HttpGet("approvals/{transactionType:int}/{documentId:long}")]
    public async Task<IActionResult> Status(int transactionType, long documentId, CancellationToken ct)
    {
        if (!Enum.IsDefined((TransactionTypeCode)transactionType))
        {
            return BadRequest(ApiResponse.Fail("INVALID_TRANSACTION_TYPE", "The transaction type is not recognised."));
        }

        var status = await approvals.GetStatusAsync((TransactionTypeCode)transactionType, documentId, ct);

        return status is null
            ? Ok(ApiResponse<ApprovalStatusDto?>.Ok(null, "This document has no approval chain."))
            : Ok(ApiResponse<ApprovalStatusDto>.Ok(status));
    }
}
