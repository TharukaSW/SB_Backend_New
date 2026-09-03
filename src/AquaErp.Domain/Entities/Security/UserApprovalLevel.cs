using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Security;

/// <summary>
/// Grants one user the authority to approve one level of one transaction type.
/// A user may hold several levels, and several users may hold the same level.
/// </summary>
public class UserApprovalLevel : AuditableEntity
{
    public long UserId { get; set; }
    public TransactionTypeCode TransactionType { get; set; }
    public long ApprovalLevelId { get; set; }
    public bool IsActive { get; set; } = true;

    public User User { get; set; } = null!;
    public ApprovalLevel ApprovalLevel { get; set; } = null!;
}
