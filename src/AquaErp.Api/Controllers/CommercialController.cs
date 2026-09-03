using AquaErp.Api.Common;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Finance;
using AquaErp.Application.Dtos.Production;
using AquaErp.Application.Dtos.Sales;
using AquaErp.Application.Services.Finance;
using AquaErp.Application.Services.Production;
using AquaErp.Application.Services.Sales;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaErp.Api.Controllers;

[ApiController]
[Route("api/sales-orders")]
[Authorize]
public sealed class SalesOrdersController(ISalesOrderService orders) : ControllerBase
{
    [HttpGet]
    [RequirePermission("SALES_ORDER")]
    public async Task<IActionResult> Get([FromQuery] SalesOrderQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await orders.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("SALES_ORDER")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var order = await orders.GetByIdAsync(id, ct);
        return order is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Sales order not found."))
            : Ok(ApiResponse<SalesOrderDetailDto>.Ok(order));
    }

    [HttpPost]
    [RequirePermission("SALES_ORDER", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveSalesOrderRequest request, CancellationToken ct)
        => (await orders.CreateAsync(request, ct)).ToActionResult("Sales order created.");

    [HttpPut("{id:long}")]
    [RequirePermission("SALES_ORDER", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveSalesOrderRequest request, CancellationToken ct)
        => (await orders.UpdateAsync(id, request, ct)).ToActionResult("Sales order updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("SALES_ORDER", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await orders.DeleteAsync(id, ct)).ToActionResult("Sales order deleted.");

    [HttpPost("{id:long}/submit")]
    [RequirePermission("SALES_ORDER", FormAction.Modify)]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
        => (await orders.SubmitAsync(id, ct)).ToActionResult("Sales order submitted.");

    [HttpPost("{id:long}/approve")]
    [RequirePermission("SALES_ORDER", FormAction.Approve)]
    public async Task<IActionResult> Approve(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await orders.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("{id:long}/reject")]
    [RequirePermission("SALES_ORDER", FormAction.Approve)]
    public async Task<IActionResult> Reject(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await orders.RejectAsync(id, request.Remarks ?? string.Empty, ct)).ToActionResult("Sales order rejected.");

    [HttpPost("{id:long}/cancel")]
    [RequirePermission("SALES_ORDER", FormAction.Modify)]
    public async Task<IActionResult> Cancel(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await orders.CancelAsync(id, request.Reason, ct)).ToActionResult("Sales order cancelled.");

    /// <summary>Order lines still awaiting delivery, used to populate a dispatch note.</summary>
    [HttpGet("pending-lines")]
    [RequirePermission("DISPATCH")]
    public async Task<IActionResult> PendingLines([FromQuery] long customerId, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await orders.GetPendingLinesAsync(customerId, ct)));
}

[ApiController]
[Route("api/dispatches")]
[Authorize]
public sealed class DispatchesController(IDispatchService dispatches) : ControllerBase
{
    [HttpGet]
    [RequirePermission("DISPATCH")]
    public async Task<IActionResult> Get([FromQuery] DispatchQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await dispatches.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("DISPATCH")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var dispatch = await dispatches.GetByIdAsync(id, ct);
        return dispatch is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Dispatch not found."))
            : Ok(ApiResponse<DispatchDetailDto>.Ok(dispatch));
    }

    [HttpPost]
    [RequirePermission("DISPATCH", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveDispatchRequest request, CancellationToken ct)
        => (await dispatches.CreateAsync(request, ct)).ToActionResult("Dispatch created.");

    [HttpPut("{id:long}")]
    [RequirePermission("DISPATCH", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveDispatchRequest request, CancellationToken ct)
        => (await dispatches.UpdateAsync(id, request, ct)).ToActionResult("Dispatch updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("DISPATCH", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await dispatches.DeleteAsync(id, ct)).ToActionResult("Dispatch deleted.");

    [HttpPost("{id:long}/submit")]
    [RequirePermission("DISPATCH", FormAction.Modify)]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
        => (await dispatches.SubmitAsync(id, ct)).ToActionResult("Dispatch submitted.");

    [HttpPost("{id:long}/approve")]
    [RequirePermission("DISPATCH", FormAction.Approve)]
    public async Task<IActionResult> Approve(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await dispatches.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("{id:long}/reject")]
    [RequirePermission("DISPATCH", FormAction.Approve)]
    public async Task<IActionResult> Reject(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await dispatches.RejectAsync(id, request.Remarks ?? string.Empty, ct)).ToActionResult("Dispatch rejected.");

    [HttpPost("{id:long}/cancel")]
    [RequirePermission("DISPATCH", FormAction.Modify)]
    public async Task<IActionResult> Cancel(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await dispatches.CancelAsync(id, request.Reason, ct)).ToActionResult("Dispatch cancelled.");
}

[ApiController]
[Route("api/production")]
[Authorize]
public sealed class ProductionController(
    IBomService boms,
    IProductionService production) : ControllerBase
{
    // ---------- Bills of material ----------

    [HttpGet("bom")]
    [RequirePermission("BOM")]
    public async Task<IActionResult> GetBoms([FromQuery] long? itemId, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await boms.GetAllAsync(itemId, ct)));

    [HttpGet("bom/{id:long}")]
    [RequirePermission("BOM")]
    public async Task<IActionResult> GetBom(long id, CancellationToken ct)
    {
        var bom = await boms.GetByIdAsync(id, ct);
        return bom is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Bill of material not found."))
            : Ok(ApiResponse<BomDetailDto>.Ok(bom));
    }

    [HttpPost("bom")]
    [RequirePermission("BOM", FormAction.Insert)]
    public async Task<IActionResult> CreateBom(SaveBomRequest request, CancellationToken ct)
        => (await boms.CreateAsync(request, ct)).ToActionResult("Bill of material created.");

    [HttpPut("bom/{id:long}")]
    [RequirePermission("BOM", FormAction.Modify)]
    public async Task<IActionResult> UpdateBom(long id, SaveBomRequest request, CancellationToken ct)
        => (await boms.UpdateAsync(id, request, ct)).ToActionResult("Bill of material updated.");

    [HttpDelete("bom/{id:long}")]
    [RequirePermission("BOM", FormAction.Delete)]
    public async Task<IActionResult> DeleteBom(long id, CancellationToken ct)
        => (await boms.DeleteAsync(id, ct)).ToActionResult("Bill of material deleted.");

    /// <summary>
    /// Scales the active recipe to a target output and reports any component shortfall, so a run
    /// can be planned and pre-filled before anyone starts the line.
    /// </summary>
    [HttpGet("bom/explode")]
    [RequirePermission("PRODUCTION_ORDER")]
    public async Task<IActionResult> Explode(
        [FromQuery] long itemId, [FromQuery] decimal targetQuantity, CancellationToken ct)
        => (await boms.ExplodeAsync(itemId, targetQuantity, ct)).ToActionResult();

    // ---------- Production orders ----------

    [HttpGet("orders")]
    [RequirePermission("PRODUCTION_ORDER")]
    public async Task<IActionResult> GetOrders([FromQuery] ProductionOrderQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await production.GetPagedAsync(query, ct)));

    [HttpGet("orders/{id:long}")]
    [RequirePermission("PRODUCTION_ORDER")]
    public async Task<IActionResult> GetOrder(long id, CancellationToken ct)
    {
        var order = await production.GetByIdAsync(id, ct);
        return order is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Production order not found."))
            : Ok(ApiResponse<ProductionOrderDetailDto>.Ok(order));
    }

    [HttpPost("orders")]
    [RequirePermission("PRODUCTION_ORDER", FormAction.Insert)]
    public async Task<IActionResult> CreateOrder(SaveProductionOrderRequest request, CancellationToken ct)
        => (await production.CreateAsync(request, ct)).ToActionResult("Production order created.");

    [HttpPut("orders/{id:long}")]
    [RequirePermission("PRODUCTION_ORDER", FormAction.Modify)]
    public async Task<IActionResult> UpdateOrder(
        long id, SaveProductionOrderRequest request, CancellationToken ct)
        => (await production.UpdateAsync(id, request, ct)).ToActionResult("Production order updated.");

    [HttpDelete("orders/{id:long}")]
    [RequirePermission("PRODUCTION_ORDER", FormAction.Delete)]
    public async Task<IActionResult> DeleteOrder(long id, CancellationToken ct)
        => (await production.DeleteAsync(id, ct)).ToActionResult("Production order deleted.");

    [HttpPost("orders/{id:long}/submit")]
    [RequirePermission("PRODUCTION_ORDER", FormAction.Modify)]
    public async Task<IActionResult> SubmitOrder(long id, CancellationToken ct)
        => (await production.SubmitAsync(id, ct)).ToActionResult("Production order submitted.");

    [HttpPost("orders/{id:long}/approve")]
    [RequirePermission("PRODUCTION_ORDER", FormAction.Approve)]
    public async Task<IActionResult> ApproveOrder(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await production.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("orders/{id:long}/reject")]
    [RequirePermission("PRODUCTION_ORDER", FormAction.Approve)]
    public async Task<IActionResult> RejectOrder(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await production.RejectAsync(id, request.Remarks ?? string.Empty, ct))
            .ToActionResult("Production order rejected.");

    [HttpPost("orders/{id:long}/cancel")]
    [RequirePermission("PRODUCTION_ORDER", FormAction.Modify)]
    public async Task<IActionResult> CancelOrder(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await production.CancelAsync(id, request.Reason, ct)).ToActionResult("Production order cancelled.");
}

[ApiController]
[Route("api/finance")]
[Authorize]
public sealed class FinanceController(
    IInvoiceService invoices,
    IPaymentService payments,
    IExpenseService expenses) : ControllerBase
{
    // ---------- Invoices ----------

    [HttpGet("invoices")]
    [RequirePermission("INVOICE")]
    public async Task<IActionResult> GetInvoices([FromQuery] InvoiceQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await invoices.GetPagedAsync(query, ct)));

    [HttpGet("invoices/{id:long}")]
    [RequirePermission("INVOICE")]
    public async Task<IActionResult> GetInvoice(long id, CancellationToken ct)
    {
        var invoice = await invoices.GetByIdAsync(id, ct);
        return invoice is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Invoice not found."))
            : Ok(ApiResponse<InvoiceDetailDto>.Ok(invoice));
    }

    [HttpPost("invoices/purchase")]
    [RequirePermission("INVOICE", FormAction.Insert)]
    public async Task<IActionResult> CreatePurchaseInvoice(
        CreatePurchaseInvoiceRequest request, CancellationToken ct)
        => (await invoices.CreatePurchaseInvoiceAsync(request, ct)).ToActionResult("Purchase invoice raised.");

    [HttpPost("invoices/sales")]
    [RequirePermission("INVOICE", FormAction.Insert)]
    public async Task<IActionResult> CreateSalesInvoice(
        CreateSalesInvoiceRequest request, CancellationToken ct)
        => (await invoices.CreateSalesInvoiceAsync(request, ct)).ToActionResult("Sales invoice raised.");

    /// <summary>Accepts or disputes the variance between a supplier invoice and the receipt.</summary>
    [HttpPost("invoices/{id:long}/match")]
    [RequirePermission("INVOICE", FormAction.Approve)]
    public async Task<IActionResult> ResolveMatch(long id, MatchInvoiceRequest request, CancellationToken ct)
        => (await invoices.ResolveMatchAsync(id, request, ct)).ToActionResult("Match resolved.");

    [HttpPost("invoices/{id:long}/cancel")]
    [RequirePermission("INVOICE", FormAction.Modify)]
    public async Task<IActionResult> CancelInvoice(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await invoices.CancelAsync(id, request.Reason, ct)).ToActionResult("Invoice cancelled.");

    [HttpGet("invoices/outstanding")]
    [RequirePermission("PAYMENT")]
    public async Task<IActionResult> Outstanding(
        [FromQuery] int partyType, [FromQuery] long partyId, [FromQuery] bool isPurchase, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await invoices.GetOutstandingAsync(partyType, partyId, isPurchase, ct)));

    // ---------- Payments and receipts ----------

    [HttpGet("payments")]
    [RequirePermission("PAYMENT")]
    public async Task<IActionResult> GetPayments([FromQuery] PaymentQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await payments.GetPagedAsync(query, ct)));

    [HttpGet("payments/{id:long}")]
    [RequirePermission("PAYMENT")]
    public async Task<IActionResult> GetPayment(long id, CancellationToken ct)
    {
        var payment = await payments.GetByIdAsync(id, ct);
        return payment is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Payment not found."))
            : Ok(ApiResponse<PaymentDetailDto>.Ok(payment));
    }

    [HttpPost("payments")]
    [RequirePermission("PAYMENT", FormAction.Insert)]
    public async Task<IActionResult> CreatePayment(SavePaymentRequest request, CancellationToken ct)
        => (await payments.CreateAsync(request, ct)).ToActionResult("Payment recorded.");

    [HttpPost("payments/{id:long}/cancel")]
    [RequirePermission("PAYMENT", FormAction.Modify)]
    public async Task<IActionResult> CancelPayment(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await payments.CancelAsync(id, request.Reason, ct)).ToActionResult("Payment cancelled.");

    // ---------- Expenses ----------

    [HttpGet("expenses")]
    [RequirePermission("EXPENSE")]
    public async Task<IActionResult> GetExpenses([FromQuery] ExpenseQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await expenses.GetPagedAsync(query, ct)));

    [HttpGet("expenses/{id:long}")]
    [RequirePermission("EXPENSE")]
    public async Task<IActionResult> GetExpense(long id, CancellationToken ct)
    {
        var expense = await expenses.GetByIdAsync(id, ct);
        return expense is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Expense not found."))
            : Ok(ApiResponse<ExpenseDetailDto>.Ok(expense));
    }

    [HttpPost("expenses")]
    [RequirePermission("EXPENSE", FormAction.Insert)]
    public async Task<IActionResult> CreateExpense(SaveExpenseRequest request, CancellationToken ct)
        => (await expenses.CreateAsync(request, ct)).ToActionResult("Expense created.");

    [HttpPut("expenses/{id:long}")]
    [RequirePermission("EXPENSE", FormAction.Modify)]
    public async Task<IActionResult> UpdateExpense(long id, SaveExpenseRequest request, CancellationToken ct)
        => (await expenses.UpdateAsync(id, request, ct)).ToActionResult("Expense updated.");

    [HttpDelete("expenses/{id:long}")]
    [RequirePermission("EXPENSE", FormAction.Delete)]
    public async Task<IActionResult> DeleteExpense(long id, CancellationToken ct)
        => (await expenses.DeleteAsync(id, ct)).ToActionResult("Expense deleted.");

    [HttpPost("expenses/{id:long}/submit")]
    [RequirePermission("EXPENSE", FormAction.Modify)]
    public async Task<IActionResult> SubmitExpense(long id, CancellationToken ct)
        => (await expenses.SubmitAsync(id, ct)).ToActionResult("Expense submitted.");

    [HttpPost("expenses/{id:long}/approve")]
    [RequirePermission("EXPENSE", FormAction.Approve)]
    public async Task<IActionResult> ApproveExpense(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await expenses.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("expenses/{id:long}/reject")]
    [RequirePermission("EXPENSE", FormAction.Approve)]
    public async Task<IActionResult> RejectExpense(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await expenses.RejectAsync(id, request.Remarks ?? string.Empty, ct)).ToActionResult("Expense rejected.");
}
