using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Security;

/// <summary>Append-only audit trail of every state-changing request.</summary>
public class ActivityLog : BaseEntity
{
    public long? UserId { get; set; }
    public string? Username { get; set; }
    public string Action { get; set; } = null!;
    public string? EntityName { get; set; }
    public long? EntityId { get; set; }
    public string? DocumentNo { get; set; }
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedOn { get; set; }

    public User? User { get; set; }
}
