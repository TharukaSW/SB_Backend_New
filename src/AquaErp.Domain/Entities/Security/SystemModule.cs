using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Security;

/// <summary>Top level sidebar group, e.g. Procurement, Inventory, HR.</summary>
public class SystemModule : BaseEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Icon { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<SystemForm> Forms { get; set; } = [];
}
