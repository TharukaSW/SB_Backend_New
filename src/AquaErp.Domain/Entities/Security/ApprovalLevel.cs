using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Security;

/// <summary>
/// A named approval authority, e.g. "Supervisor", "Stores Manager", "Finance Manager".
/// Levels are reusable across transaction types.
/// </summary>
public class ApprovalLevel : AuditableEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<TransactionApprovalSetup> TransactionSetups { get; set; } = [];
    public ICollection<UserApprovalLevel> UserAssignments { get; set; } = [];
}
