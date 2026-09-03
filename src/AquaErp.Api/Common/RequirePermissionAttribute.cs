using AquaErp.Application.Abstractions;
using AquaErp.Application.Common.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AquaErp.Api.Common;

/// <summary>
/// Enforces a form privilege on an endpoint.
///
/// The form code matches a row in SystemForms, which is the same table that drives the sidebar
/// and the access setup matrix. That single source is what makes an administrator ticking a box
/// on the access screen actually change what the API allows, with no parallel list of
/// permission strings to keep in step.
///
/// Privileges are read per request rather than carried in the token, so revoking access takes
/// effect immediately rather than when the token happens to expire.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequirePermissionAttribute(string formCode, FormAction action = FormAction.View)
    : Attribute, IAsyncAuthorizationFilter
{
    public string FormCode { get; } = formCode;
    public FormAction Action { get; } = action;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var currentUser = context.HttpContext.RequestServices.GetRequiredService<ICurrentUser>();

        if (currentUser.UserId is not { } userId)
        {
            context.Result = new ObjectResult(
                ApiResponse.Fail("UNAUTHENTICATED", "You must be signed in to perform this action."))
            {
                StatusCode = StatusCodes.Status401Unauthorized
            };
            return;
        }

        var permissions = context.HttpContext.RequestServices.GetRequiredService<IPermissionService>();

        if (await permissions.HasPermissionAsync(userId, FormCode, Action, context.HttpContext.RequestAborted))
        {
            return;
        }

        // The message names the action rather than the internal form code, so the operator can
        // tell their administrator what to grant.
        context.Result = new ObjectResult(
            ApiResponse.Fail("FORBIDDEN",
                $"You do not have {Action.ToString().ToLowerInvariant()} permission for this page."))
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
    }
}
