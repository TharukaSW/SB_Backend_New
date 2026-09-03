namespace AquaErp.Application.Dtos.Security;

public record UserListDto(
    long Id,
    string UserCode,
    string Username,
    string FullName,
    string? Email,
    string? Phone,
    long UserGroupId,
    string UserGroupName,
    string? EmployeeName,
    bool IsActive,
    DateTime? LastLoginOn);

public record UserDetailDto(
    long Id,
    string UserCode,
    string Username,
    string FullName,
    string? Email,
    string? Phone,
    long UserGroupId,
    string UserGroupName,
    long? EmployeeId,
    string? EmployeeName,
    bool IsActive,
    bool MustChangePassword,
    DateTime? LastLoginOn,
    IReadOnlyList<UserFormPrivilegeDto> Overrides,
    IReadOnlyList<UserApprovalLevelDto> ApprovalLevels);

public record CreateUserRequest(
    string UserCode,
    string Username,
    string FullName,
    string Password,
    string? Email,
    string? Phone,
    long UserGroupId,
    long? EmployeeId,
    bool IsActive,
    bool MustChangePassword);

public record UpdateUserRequest(
    string FullName,
    string? Email,
    string? Phone,
    long UserGroupId,
    long? EmployeeId,
    bool IsActive);

public record ResetPasswordRequest(string NewPassword, bool MustChangePassword);

/// <summary>A single per user override of the group baseline.</summary>
public record UserFormPrivilegeDto(
    long FormId,
    string FormCode,
    string FormName,
    bool CanView,
    bool CanInsert,
    bool CanModify,
    bool CanDelete,
    bool CanPrint,
    bool CanApprove);

public record UserApprovalLevelDto(
    long Id,
    int TransactionType,
    string TransactionName,
    long ApprovalLevelId,
    string ApprovalLevelName,
    bool IsActive);
