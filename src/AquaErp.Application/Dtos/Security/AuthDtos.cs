namespace AquaErp.Application.Dtos.Security;

public record LoginRequest(string Username, string Password);

public record RefreshRequest(string RefreshToken);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public record AuthResultDto(
    string AccessToken,
    string RefreshToken,
    DateTime ExpiresOn,
    CurrentUserDto User);

/// <summary>
/// Everything the shell needs on sign in: who the user is, the menu they may see and the
/// per form privileges, so the client never has to guess what to render.
/// </summary>
public record CurrentUserDto(
    long Id,
    string UserCode,
    string Username,
    string FullName,
    string? Email,
    long UserGroupId,
    string UserGroupName,
    bool IsAdministrator,
    bool MustChangePassword,
    long? EmployeeId,
    IReadOnlyList<UserPermissionDto> Permissions,
    IReadOnlyList<MenuModuleDto> Menu);

/// <summary>Effective rights on one form after group and user rows have been merged.</summary>
public record UserPermissionDto(
    string FormCode,
    string Route,
    bool CanView,
    bool CanInsert,
    bool CanModify,
    bool CanDelete,
    bool CanPrint,
    bool CanApprove);

public record MenuModuleDto(
    long Id,
    string Code,
    string Name,
    string? Icon,
    int SortOrder,
    IReadOnlyList<MenuFormDto> Forms);

public record MenuFormDto(
    long Id,
    string Code,
    string Name,
    string Route,
    string? Icon,
    int SortOrder);
