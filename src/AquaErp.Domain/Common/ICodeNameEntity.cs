namespace AquaErp.Domain.Common;

/// <summary>
/// Shape shared by every simple code and name master. Declaring it lets one generic query
/// serve all of them, which is what keeps ten near-identical services from existing.
/// </summary>
public interface ICodeNameEntity
{
    long Id { get; }
    string Code { get; set; }
    string Name { get; set; }
    bool IsActive { get; set; }
}
