using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Security;

public class RefreshToken : BaseEntity
{
    public long UserId { get; set; }
    public string Token { get; set; } = null!;
    public DateTime ExpiresOn { get; set; }
    public DateTime CreatedOn { get; set; }
    public DateTime? RevokedOn { get; set; }
    public string? ReplacedByToken { get; set; }
    public string? CreatedByIp { get; set; }

    public bool IsActive => RevokedOn is null && DateTime.UtcNow < ExpiresOn;

    public User User { get; set; } = null!;
}
