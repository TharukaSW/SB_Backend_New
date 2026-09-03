using AquaErp.Api.Common;
using AquaErp.Application.Abstractions;
using AquaErp.Application.Dtos.Security;
using AquaErp.Application.Services.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaErp.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAuthService auth) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
        => (await auth.LoginAsync(request, ct)).ToActionResult();

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<IActionResult> Refresh(RefreshRequest request, CancellationToken ct)
        => (await auth.RefreshAsync(request, ct)).ToActionResult();

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
        => (await auth.LogoutAsync(request.RefreshToken, ct)).ToActionResult("Signed out.");

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
        => (await auth.ChangePasswordAsync(request, ct)).ToActionResult("Password changed.");

    /// <summary>
    /// Identity, menu and privileges for the signed in user. The shell calls this on start so a
    /// privilege change takes effect on refresh rather than waiting for the token to expire.
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct)
    {
        var user = await auth.GetCurrentUserAsync(ct);

        return user is null
            ? Unauthorized(ApiResponse.Fail("UNAUTHENTICATED", "Your session is no longer valid."))
            : Ok(ApiResponse<CurrentUserDto>.Ok(user));
    }
}

/// <summary>
/// Everything an administrator uses to control access: users, access levels, the page matrix
/// and the approval chains.
/// </summary>
[ApiController]
[Route("api/admin")]
[Authorize]
public sealed class AdministrationController(
    IUserService users,
    IAccessControlService access,
    IApprovalSetupService approvalSetup,
    IActivityLogService activityLog) : ControllerBase
{
    // ---------- Users ----------

    [HttpGet("users")]
    [RequirePermission("USER")]
    public async Task<IActionResult> GetUsers(
        [FromQuery] Application.Common.Models.QueryParameters query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await users.GetPagedAsync(query, ct)));

    [HttpGet("users/{id:long}")]
    [RequirePermission("USER")]
    public async Task<IActionResult> GetUser(long id, CancellationToken ct)
    {
        var user = await users.GetByIdAsync(id, ct);
        return user is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "User not found."))
            : Ok(ApiResponse<UserDetailDto>.Ok(user));
    }

    [HttpPost("users")]
    [RequirePermission("USER", FormAction.Insert)]
    public async Task<IActionResult> CreateUser(CreateUserRequest request, CancellationToken ct)
        => (await users.CreateAsync(request, ct)).ToActionResult("User created.");

    [HttpPut("users/{id:long}")]
    [RequirePermission("USER", FormAction.Modify)]
    public async Task<IActionResult> UpdateUser(long id, UpdateUserRequest request, CancellationToken ct)
        => (await users.UpdateAsync(id, request, ct)).ToActionResult("User updated.");

    [HttpDelete("users/{id:long}")]
    [RequirePermission("USER", FormAction.Delete)]
    public async Task<IActionResult> DeleteUser(long id, CancellationToken ct)
        => (await users.DeleteAsync(id, ct)).ToActionResult("User deleted.");

    [HttpPost("users/{id:long}/reset-password")]
    [RequirePermission("USER", FormAction.Modify)]
    public async Task<IActionResult> ResetPassword(long id, ResetPasswordRequest request, CancellationToken ct)
        => (await users.ResetPasswordAsync(id, request, ct)).ToActionResult("Password reset.");

    [HttpPost("users/{id:long}/active")]
    [RequirePermission("USER", FormAction.Modify)]
    public async Task<IActionResult> SetUserActive(long id, [FromQuery] bool isActive, CancellationToken ct)
        => (await users.SetActiveAsync(id, isActive, ct)).ToActionResult();

    [HttpPost("users/{id:long}/unlock")]
    [RequirePermission("USER", FormAction.Modify)]
    public async Task<IActionResult> UnlockUser(long id, CancellationToken ct)
        => (await users.UnlockAsync(id, ct)).ToActionResult("Account unlocked.");

    [HttpGet("users/lookup")]
    [Authorize]
    public async Task<IActionResult> LookupUsers([FromQuery] string? search, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await users.LookupAsync(search, ct)));

    // ---------- Access levels ----------

    [HttpGet("user-groups")]
    [RequirePermission("USER_GROUP")]
    public async Task<IActionResult> GetGroups(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await access.GetGroupsAsync(ct)));

    [HttpGet("user-groups/{id:long}")]
    [RequirePermission("USER_GROUP")]
    public async Task<IActionResult> GetGroup(long id, CancellationToken ct)
    {
        var group = await access.GetGroupAsync(id, ct);
        return group is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Access level not found."))
            : Ok(ApiResponse<UserGroupDetailDto>.Ok(group));
    }

    [HttpPost("user-groups")]
    [RequirePermission("USER_GROUP", FormAction.Insert)]
    public async Task<IActionResult> CreateGroup(SaveUserGroupRequest request, CancellationToken ct)
        => (await access.CreateGroupAsync(request, ct)).ToActionResult("Access level created.");

    [HttpPut("user-groups/{id:long}")]
    [RequirePermission("USER_GROUP", FormAction.Modify)]
    public async Task<IActionResult> UpdateGroup(long id, SaveUserGroupRequest request, CancellationToken ct)
        => (await access.UpdateGroupAsync(id, request, ct)).ToActionResult("Access level updated.");

    [HttpDelete("user-groups/{id:long}")]
    [RequirePermission("USER_GROUP", FormAction.Delete)]
    public async Task<IActionResult> DeleteGroup(long id, CancellationToken ct)
        => (await access.DeleteGroupAsync(id, ct)).ToActionResult("Access level deleted.");

    [HttpPut("user-groups/{id:long}/privileges")]
    [RequirePermission("USER_GROUP", FormAction.Modify)]
    public async Task<IActionResult> SaveGroupPrivileges(
        long id, SaveGroupPrivilegesRequest request, CancellationToken ct)
        => (await access.SaveGroupPrivilegesAsync(id, request, ct)).ToActionResult("Access saved.");

    [HttpPost("user-groups/{id:long}/copy-from/{sourceId:long}")]
    [RequirePermission("USER_GROUP", FormAction.Modify)]
    public async Task<IActionResult> CopyGroupPrivileges(long id, long sourceId, CancellationToken ct)
        => (await access.CopyGroupPrivilegesAsync(sourceId, id, ct)).ToActionResult("Access copied.");

    // ---------- Per user overrides ----------

    [HttpGet("users/{id:long}/privileges")]
    [RequirePermission("USER")]
    public async Task<IActionResult> GetUserPrivileges(long id, CancellationToken ct)
    {
        var privileges = await access.GetUserPrivilegesAsync(id, ct);
        return privileges is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "User not found."))
            : Ok(ApiResponse<UserGroupDetailDto>.Ok(privileges));
    }

    [HttpPut("users/{id:long}/privileges")]
    [RequirePermission("USER", FormAction.Modify)]
    public async Task<IActionResult> SaveUserPrivileges(
        long id, SaveUserPrivilegesRequest request, CancellationToken ct)
        => (await access.SaveUserPrivilegesAsync(id, request, ct)).ToActionResult("Overrides saved.");

    [HttpDelete("users/{id:long}/privileges")]
    [RequirePermission("USER", FormAction.Modify)]
    public async Task<IActionResult> ClearUserPrivileges(long id, CancellationToken ct)
        => (await access.ClearUserOverridesAsync(id, ct)).ToActionResult("Overrides cleared.");

    // ---------- Page enable and disable ----------

    [HttpGet("forms")]
    [RequirePermission("FORM_ACCESS")]
    public async Task<IActionResult> GetForms(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await access.GetFormsAsync(ct)));

    [HttpPut("forms/{id:long}/enabled")]
    [RequirePermission("FORM_ACCESS", FormAction.Modify)]
    public async Task<IActionResult> ToggleForm(long id, ToggleFormRequest request, CancellationToken ct)
        => (await access.ToggleFormAsync(id, request, ct)).ToActionResult("Page updated.");

    // ---------- Approval configuration ----------

    [HttpGet("approval-levels")]
    [RequirePermission("APPROVAL_LEVEL")]
    public async Task<IActionResult> GetApprovalLevels(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await approvalSetup.GetLevelsAsync(ct)));

    [HttpPost("approval-levels")]
    [RequirePermission("APPROVAL_LEVEL", FormAction.Insert)]
    public async Task<IActionResult> CreateApprovalLevel(SaveApprovalLevelRequest request, CancellationToken ct)
        => (await approvalSetup.CreateLevelAsync(request, ct)).ToActionResult("Approval level created.");

    [HttpPut("approval-levels/{id:long}")]
    [RequirePermission("APPROVAL_LEVEL", FormAction.Modify)]
    public async Task<IActionResult> UpdateApprovalLevel(
        long id, SaveApprovalLevelRequest request, CancellationToken ct)
        => (await approvalSetup.UpdateLevelAsync(id, request, ct)).ToActionResult("Approval level updated.");

    [HttpDelete("approval-levels/{id:long}")]
    [RequirePermission("APPROVAL_LEVEL", FormAction.Delete)]
    public async Task<IActionResult> DeleteApprovalLevel(long id, CancellationToken ct)
        => (await approvalSetup.DeleteLevelAsync(id, ct)).ToActionResult("Approval level deleted.");

    [HttpGet("transaction-types")]
    [Authorize]
    public async Task<IActionResult> GetTransactionTypes(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await approvalSetup.GetTransactionTypesAsync(ct)));

    [HttpGet("approval-setup")]
    [RequirePermission("APPROVAL_SETUP")]
    public async Task<IActionResult> GetApprovalChains(CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await approvalSetup.GetAllChainsAsync(ct)));

    [HttpGet("approval-setup/{transactionType:int}")]
    [RequirePermission("APPROVAL_SETUP")]
    public async Task<IActionResult> GetApprovalChain(int transactionType, CancellationToken ct)
    {
        var chain = await approvalSetup.GetChainAsync(transactionType, ct);
        return chain is null
            ? NotFound(ApiResponse.Fail("NOT_FOUND", "Transaction type not recognised."))
            : Ok(ApiResponse<TransactionApprovalDto>.Ok(chain));
    }

    [HttpPut("approval-setup")]
    [RequirePermission("APPROVAL_SETUP", FormAction.Modify)]
    public async Task<IActionResult> SaveApprovalChain(
        SaveTransactionApprovalRequest request, CancellationToken ct)
        => (await approvalSetup.SaveChainAsync(request, ct)).ToActionResult("Approval chain saved.");

    [HttpPut("users/{id:long}/approval-levels")]
    [RequirePermission("USER", FormAction.Modify)]
    public async Task<IActionResult> SaveUserApprovalLevels(
        long id, SaveUserApprovalLevelsRequest request, CancellationToken ct)
        => (await users.SaveApprovalLevelsAsync(id, request, ct)).ToActionResult("Approval levels saved.");

    /// <summary>The audit trail. Read only, because a trail that can be edited proves nothing.</summary>
    [HttpGet("activity-log")]
    [RequirePermission("ACTIVITY_LOG")]
    public async Task<IActionResult> GetActivityLog(
        [FromQuery] Application.Common.Models.QueryParameters query, CancellationToken ct)
        => Ok(ApiResponse<object>.Ok(await activityLog.GetPagedAsync(query, ct)));
}
