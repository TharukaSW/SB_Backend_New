using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Accounting;

/// <summary>
/// One accounting month. Postings are rejected into closed periods, which is what makes
/// a published profit and loss stable.
/// </summary>
public class FiscalPeriod : AuditableEntity
{
    public int Year { get; set; }
    public int Month { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public FiscalPeriodStatus Status { get; set; } = FiscalPeriodStatus.Open;
    public DateTime? ClosedOn { get; set; }
    public long? ClosedBy { get; set; }
}
