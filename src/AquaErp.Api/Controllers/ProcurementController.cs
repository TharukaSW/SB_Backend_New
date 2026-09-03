using AquaErp.Api.Common;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Models;
using AquaErp.Application.Dtos.Procurement;
using AquaErp.Application.Services.Procurement;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaErp.Api.Controllers;

/// <summary>
/// Purchase orders, both regular and direct. The direct flow is the same document with IsDirect
/// set, guarded by its own form code so an administrator can grant one without the other.
/// </summary>
[ApiController]
[Route("api/purchase-orders")]
[Authorize]
public sealed class PurchaseOrdersController(IPurchaseOrderService orders) : ControllerBase
{
    [HttpGet]
    [RequirePermission("PURCHASE_ORDER")]
    public async Task<IActionResult> Get([FromQuery] PurchaseOrderQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await orders.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("PURCHASE_ORDER")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var order = await orders.GetByIdAsync(id, ct);
        return order is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Purchase order not found."))
            : Ok(ApiResponse<PurchaseOrderDetailDto>.Ok(order));
    }

    [HttpPost]
    [RequirePermission("PURCHASE_ORDER", FormAction.Insert)]
    public async Task<IActionResult> Create(SavePurchaseOrderRequest request, CancellationToken ct)
        => (await orders.CreateAsync(request, ct)).ToActionResult("Purchase order created.");

    [HttpPut("{id:long}")]
    [RequirePermission("PURCHASE_ORDER", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SavePurchaseOrderRequest request, CancellationToken ct)
        => (await orders.UpdateAsync(id, request, ct)).ToActionResult("Purchase order updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("PURCHASE_ORDER", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await orders.DeleteAsync(id, ct)).ToActionResult("Purchase order deleted.");

    [HttpPost("{id:long}/submit")]
    [RequirePermission("PURCHASE_ORDER", FormAction.Modify)]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
        => (await orders.SubmitAsync(id, ct)).ToActionResult("Purchase order submitted.");

    [HttpPost("{id:long}/approve")]
    [RequirePermission("PURCHASE_ORDER", FormAction.Approve)]
    public async Task<IActionResult> Approve(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await orders.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("{id:long}/reject")]
    [RequirePermission("PURCHASE_ORDER", FormAction.Approve)]
    public async Task<IActionResult> Reject(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await orders.RejectAsync(id, request.Remarks ?? string.Empty, ct)).ToActionResult("Purchase order rejected.");

    [HttpPost("{id:long}/cancel")]
    [RequirePermission("PURCHASE_ORDER", FormAction.Modify)]
    public async Task<IActionResult> Cancel(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await orders.CancelAsync(id, request.Reason, ct)).ToActionResult("Purchase order cancelled.");

    [HttpPost("{id:long}/close")]
    [RequirePermission("PURCHASE_ORDER", FormAction.Modify)]
    public async Task<IActionResult> Close(long id, CancellationToken ct)
        => (await orders.CloseAsync(id, ct)).ToActionResult("Purchase order closed.");

    /// <summary>Open order lines for a supplier, used to populate a GRN.</summary>
    [HttpGet("pending-lines")]
    [RequirePermission("GRN")]
    public async Task<IActionResult> PendingLines([FromQuery] long supplierId, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await orders.GetPendingLinesAsync(supplierId, ct)));
}

[ApiController]
[Route("api/grns")]
[Authorize]
public sealed class GrnsController(IGrnService grns) : ControllerBase
{
    [HttpGet]
    [RequirePermission("GRN")]
    public async Task<IActionResult> Get([FromQuery] GrnQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await grns.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("GRN")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var grn = await grns.GetByIdAsync(id, ct);
        return grn is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Goods received note not found."))
            : Ok(ApiResponse<GrnDetailDto>.Ok(grn));
    }

    /// <summary>
    /// Pre-flight check the entry screen calls before letting the user submit, so a mapping gap
    /// surfaces while the document is still being typed rather than at posting time.
    /// </summary>
    [HttpGet("gl-check")]
    [RequirePermission("GRN")]
    public async Task<IActionResult> CheckGlMapping([FromQuery] bool isDirect, CancellationToken ct)
        => Ok(ApiResponse<GlMappingCheckResult>.Ok(await grns.CheckGlMappingAsync(isDirect, ct)));

    [HttpPost]
    [RequirePermission("GRN", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveGrnRequest request, CancellationToken ct)
        => (await grns.CreateAsync(request, ct)).ToActionResult("Goods received note created.");

    [HttpPut("{id:long}")]
    [RequirePermission("GRN", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveGrnRequest request, CancellationToken ct)
        => (await grns.UpdateAsync(id, request, ct)).ToActionResult("Goods received note updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("GRN", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await grns.DeleteAsync(id, ct)).ToActionResult("Goods received note deleted.");

    [HttpPost("{id:long}/submit")]
    [RequirePermission("GRN", FormAction.Modify)]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
        => (await grns.SubmitAsync(id, ct)).ToActionResult("Goods received note submitted.");

    [HttpPost("{id:long}/approve")]
    [RequirePermission("GRN", FormAction.Approve)]
    public async Task<IActionResult> Approve(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await grns.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("{id:long}/reject")]
    [RequirePermission("GRN", FormAction.Approve)]
    public async Task<IActionResult> Reject(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await grns.RejectAsync(id, request.Remarks ?? string.Empty, ct)).ToActionResult("Goods received note rejected.");

    [HttpPost("{id:long}/cancel")]
    [RequirePermission("GRN", FormAction.Modify)]
    public async Task<IActionResult> Cancel(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await grns.CancelAsync(id, request.Reason, ct)).ToActionResult("Goods received note cancelled.");

    /// <summary>Receipt lines still available to send back, used to populate a supplier return.</summary>
    [HttpGet("returnable-lines")]
    [RequirePermission("SUPPLIER_RETURN")]
    public async Task<IActionResult> ReturnableLines([FromQuery] long supplierId, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await grns.GetReturnableLinesAsync(supplierId, ct)));
}

[ApiController]
[Route("api/supplier-returns")]
[Authorize]
public sealed class SupplierReturnsController(ISupplierReturnService returns) : ControllerBase
{
    [HttpGet]
    [RequirePermission("SUPPLIER_RETURN")]
    public async Task<IActionResult> Get([FromQuery] SupplierReturnQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await returns.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("SUPPLIER_RETURN")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var ret = await returns.GetByIdAsync(id, ct);
        return ret is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Supplier return not found."))
            : Ok(ApiResponse<SupplierReturnDetailDto>.Ok(ret));
    }

    [HttpPost]
    [RequirePermission("SUPPLIER_RETURN", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveSupplierReturnRequest request, CancellationToken ct)
        => (await returns.CreateAsync(request, ct)).ToActionResult("Supplier return created.");

    [HttpPut("{id:long}")]
    [RequirePermission("SUPPLIER_RETURN", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveSupplierReturnRequest request, CancellationToken ct)
        => (await returns.UpdateAsync(id, request, ct)).ToActionResult("Supplier return updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("SUPPLIER_RETURN", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await returns.DeleteAsync(id, ct)).ToActionResult("Supplier return deleted.");

    [HttpPost("{id:long}/submit")]
    [RequirePermission("SUPPLIER_RETURN", FormAction.Modify)]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
        => (await returns.SubmitAsync(id, ct)).ToActionResult("Supplier return submitted.");

    [HttpPost("{id:long}/approve")]
    [RequirePermission("SUPPLIER_RETURN", FormAction.Approve)]
    public async Task<IActionResult> Approve(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await returns.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("{id:long}/reject")]
    [RequirePermission("SUPPLIER_RETURN", FormAction.Approve)]
    public async Task<IActionResult> Reject(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await returns.RejectAsync(id, request.Remarks ?? string.Empty, ct)).ToActionResult("Supplier return rejected.");

    [HttpPost("{id:long}/cancel")]
    [RequirePermission("SUPPLIER_RETURN", FormAction.Modify)]
    public async Task<IActionResult> Cancel(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await returns.CancelAsync(id, request.Reason, ct)).ToActionResult("Supplier return cancelled.");
}

[ApiController]
[Route("api/damage-notes")]
[Authorize]
public sealed class DamageNotesController(IDamageNoteService notes) : ControllerBase
{
    [HttpGet]
    [RequirePermission("DAMAGE_NOTE")]
    public async Task<IActionResult> Get([FromQuery] DamageNoteQuery query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await notes.GetPagedAsync(query, ct)));

    [HttpGet("{id:long}")]
    [RequirePermission("DAMAGE_NOTE")]
    public async Task<IActionResult> GetById(long id, CancellationToken ct)
    {
        var note = await notes.GetByIdAsync(id, ct);
        return note is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Damage note not found."))
            : Ok(ApiResponse<DamageNoteDetailDto>.Ok(note));
    }

    [HttpPost]
    [RequirePermission("DAMAGE_NOTE", FormAction.Insert)]
    public async Task<IActionResult> Create(SaveDamageNoteRequest request, CancellationToken ct)
        => (await notes.CreateAsync(request, ct)).ToActionResult("Damage note created.");

    [HttpPut("{id:long}")]
    [RequirePermission("DAMAGE_NOTE", FormAction.Modify)]
    public async Task<IActionResult> Update(long id, SaveDamageNoteRequest request, CancellationToken ct)
        => (await notes.UpdateAsync(id, request, ct)).ToActionResult("Damage note updated.");

    [HttpDelete("{id:long}")]
    [RequirePermission("DAMAGE_NOTE", FormAction.Delete)]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
        => (await notes.DeleteAsync(id, ct)).ToActionResult("Damage note deleted.");

    [HttpPost("{id:long}/submit")]
    [RequirePermission("DAMAGE_NOTE", FormAction.Modify)]
    public async Task<IActionResult> Submit(long id, CancellationToken ct)
        => (await notes.SubmitAsync(id, ct)).ToActionResult("Damage note submitted.");

    [HttpPost("{id:long}/approve")]
    [RequirePermission("DAMAGE_NOTE", FormAction.Approve)]
    public async Task<IActionResult> Approve(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await notes.ApproveAsync(id, request.Remarks, ct)).ToActionResult("Approval recorded.");

    [HttpPost("{id:long}/reject")]
    [RequirePermission("DAMAGE_NOTE", FormAction.Approve)]
    public async Task<IActionResult> Reject(long id, ApprovalRemarksRequest request, CancellationToken ct)
        => (await notes.RejectAsync(id, request.Remarks ?? string.Empty, ct)).ToActionResult("Damage note rejected.");

    [HttpPost("{id:long}/cancel")]
    [RequirePermission("DAMAGE_NOTE", FormAction.Modify)]
    public async Task<IActionResult> Cancel(long id, CancelDocumentRequest request, CancellationToken ct)
        => (await notes.CancelAsync(id, request.Reason, ct)).ToActionResult("Damage note cancelled.");
}

/// <summary>Remarks accompanying an approve or reject action.</summary>
public record ApprovalRemarksRequest(string? Remarks);
