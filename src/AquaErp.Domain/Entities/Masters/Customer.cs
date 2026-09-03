using AquaErp.Domain.Common;

namespace AquaErp.Domain.Entities.Masters;

public class Customer : SoftDeletableEntity
{
    public string CustomerCode { get; set; } = null!;
    public string CustomerName { get; set; } = null!;
    public string? ContactPerson { get; set; }
    public string? Phone { get; set; }
    public string? Mobile { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? TaxNo { get; set; }

    /// <summary>Delivery route this customer sits on, used to group dispatches.</summary>
    public string? RouteName { get; set; }

    public long? PaymentTermId { get; set; }
    public decimal CreditLimit { get; set; }
    public int CreditDays { get; set; }
    /// <summary>Running count of returnable containers held by this customer.</summary>
    public int ContainerBalance { get; set; }

    public bool IsActive { get; set; } = true;

    public PaymentTerm? PaymentTerm { get; set; }
    public ICollection<CustomerItemPrice> ItemPrices { get; set; } = [];
}

public class CustomerItemPrice : AuditableEntity
{
    public long CustomerId { get; set; }
    public long ItemId { get; set; }
    public decimal UnitPrice { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public bool IsActive { get; set; } = true;

    public Customer Customer { get; set; } = null!;
    public Item Item { get; set; } = null!;
}
