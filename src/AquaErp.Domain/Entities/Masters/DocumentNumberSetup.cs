using AquaErp.Domain.Common;
using AquaErp.Domain.Enums;

namespace AquaErp.Domain.Entities.Masters;

/// <summary>
/// Per transaction type numbering. The counter is bumped under a row lock inside the same
/// transaction as the document, so two users saving at once can never take the same number.
/// </summary>
public class DocumentNumberSetup : AuditableEntity
{
    public TransactionTypeCode TransactionType { get; set; }
    public string Prefix { get; set; } = null!;
    public long NextNumber { get; set; } = 1;
    /// <summary>Zero padding width of the numeric part, so PO0000123 rather than PO123.</summary>
    public int NumberLength { get; set; } = 6;
    /// <summary>Inserts the year into the number and restarts the counter each January.</summary>
    public bool IncludeYear { get; set; } = true;
    public int LastResetYear { get; set; }
    public string? Separator { get; set; } = "-";
}
