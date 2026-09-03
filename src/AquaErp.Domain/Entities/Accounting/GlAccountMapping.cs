using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Accounting;

/// <summary>
/// Binds a named posting slot to a real GL account. Exactly one row per slot.
/// The whole table is seeded at install so the system can never sit in the state where
/// every posting fails because no mapping rows exist at all.
/// </summary>
public class GlAccountMapping : AuditableEntity
{
    public GlMappingSlot Slot { get; set; }
    public long? AccountId { get; set; }
    public string? Description { get; set; }

    public ChartOfAccount? Account { get; set; }
}
