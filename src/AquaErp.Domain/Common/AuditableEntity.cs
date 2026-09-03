namespace AquaErp.Domain.Common;

/// <summary>Base for every persisted entity. Identity is a 64-bit surrogate key.</summary>
public abstract class BaseEntity
{
    public long Id { get; set; }
}

/// <summary>Adds who/when audit columns. Populated centrally by the DbContext SaveChanges interceptor.</summary>
public abstract class AuditableEntity : BaseEntity
{
    public DateTime CreatedOn { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime? ModifiedOn { get; set; }
    public long? ModifiedBy { get; set; }
}

/// <summary>Auditable entity that is never hard-deleted; rows are filtered out by a global query filter.</summary>
public abstract class SoftDeletableEntity : AuditableEntity
{
    public bool IsDeleted { get; set; }
    public DateTime? DeletedOn { get; set; }
    public long? DeletedBy { get; set; }
}
