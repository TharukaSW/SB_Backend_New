namespace AquaErp.Application.Dtos.Security;

public record UserGroupListDto(
    long Id,
    string Code,
    string Name,
    string? Description,
    bool IsAdministrator,
    bool IsSystemGroup,
    bool IsActive,
    int UserCount);

/// <summary>
/// The access setup screen for one group. Every form in the system is returned, whether or
/// not it is granted, so the admin sees the complete matrix and can tick boxes directly.
/// </summary>
public record UserGroupDetailDto(
    long Id,
    string Code,
    string Name,
    string? Description,
    bool IsAdministrator,
    bool IsSystemGroup,
    bool IsActive,
    IReadOnlyList<GroupModulePrivilegeDto> Modules);

public record GroupModulePrivilegeDto(
    long ModuleId,
    string ModuleName,
    string? Icon,
    IReadOnlyList<GroupFormPrivilegeDto> Forms);

public record GroupFormPrivilegeDto(
    long FormId,
    string FormCode,
    string FormName,
    string Route,
    bool IsTransaction,
    bool IsEnabled,
    bool CanView,
    bool CanInsert,
    bool CanModify,
    bool CanDelete,
    bool CanPrint,
    bool CanApprove);

public record SaveUserGroupRequest(
    string Code,
    string Name,
    string? Description,
    bool IsActive);

/// <summary>Bulk privilege save. Rows not sent are treated as fully revoked.</summary>
public record SaveGroupPrivilegesRequest(IReadOnlyList<PrivilegeEntry> Privileges);

public record SaveUserPrivilegesRequest(IReadOnlyList<PrivilegeEntry> Privileges);

public record PrivilegeEntry(
    long FormId,
    bool CanView,
    bool CanInsert,
    bool CanModify,
    bool CanDelete,
    bool CanPrint,
    bool CanApprove);

public record SystemFormDto(
    long Id,
    long ModuleId,
    string ModuleName,
    string Code,
    string Name,
    string Route,
    string? Icon,
    int SortOrder,
    bool IsTransaction,
    int? TransactionType,
    bool IsEnabled);

/// <summary>Turns a page on or off for the whole system, independent of anyone privileges.</summary>
public record ToggleFormRequest(bool IsEnabled);
