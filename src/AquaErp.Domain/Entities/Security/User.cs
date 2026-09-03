using AquaErp.Domain.Common;
using AquaErp.Domain.Entities.Hr;

namespace AquaErp.Domain.Entities.Security;

public class User : SoftDeletableEntity
{
    public string UserCode { get; set; } = null!;
    public string Username { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string PasswordHash { get; set; } = null!;

    public long UserGroupId { get; set; }
    /// <summary>Optional link to the staff master so attendance and salary follow the person, not the login.</summary>
    public long? EmployeeId { get; set; }

    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTime? LastLoginOn { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LockedUntil { get; set; }

    public UserGroup UserGroup { get; set; } = null!;
    public Employee? Employee { get; set; }
    public ICollection<UserFormPrivilege> Privileges { get; set; } = [];
    public ICollection<UserApprovalLevel> ApprovalLevels { get; set; } = [];
    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
}
