using AquaErp.Application.Abstractions;
using AquaErp.Domain.Entities.Masters;
using AquaErp.Domain.Enums;
using AquaErp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AquaErp.Infrastructure.Services;

/// <summary>
/// Allocates document numbers by taking the counter row under an update lock, so two users
/// saving the same document type at the same moment queue rather than collide. The lock is
/// held only until the caller commits, which is why this must run inside their transaction.
/// </summary>
public sealed class DocumentNumberService(AquaErpDbContext db) : IDocumentNumberService
{
    public async Task<string> NextAsync(TransactionTypeCode type, DateOnly documentDate, CancellationToken ct = default)
    {
        var setup = await LoadForUpdateAsync(type, ct) ?? await CreateDefaultAsync(type, ct);

        // A yearly reset restarts the counter the first time a document is raised in a new year.
        if (setup.IncludeYear && setup.LastResetYear != documentDate.Year)
        {
            setup.NextNumber = 1;
            setup.LastResetYear = documentDate.Year;
        }

        var number = setup.NextNumber;
        setup.NextNumber = number + 1;

        var separator = setup.Separator ?? string.Empty;
        var numberPart = number.ToString().PadLeft(setup.NumberLength, '0');

        return setup.IncludeYear
            ? $"{setup.Prefix}{separator}{documentDate.Year}{separator}{numberPart}"
            : $"{setup.Prefix}{separator}{numberPart}";
    }

    /// <summary>
    /// UPDLOCK plus ROWLOCK takes the row exclusively for the life of the transaction without
    /// blocking readers of other transaction types.
    /// </summary>
    private Task<DocumentNumberSetup?> LoadForUpdateAsync(TransactionTypeCode type, CancellationToken ct)
        => db.DocumentNumberSetups
            .FromSqlRaw(
                "SELECT * FROM DocumentNumberSetups WITH (UPDLOCK, ROWLOCK) WHERE TransactionType = {0}",
                (int)type)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Safety net for a transaction type that was added to the enum but never seeded. Better to
    /// generate a sane number than to fail a save on a configuration gap.
    /// </summary>
    private async Task<DocumentNumberSetup> CreateDefaultAsync(TransactionTypeCode type, CancellationToken ct)
    {
        var setup = new DocumentNumberSetup
        {
            TransactionType = type,
            Prefix = DefaultPrefix(type),
            NextNumber = 1,
            NumberLength = 6,
            IncludeYear = true,
            Separator = "-"
        };

        db.DocumentNumberSetups.Add(setup);
        await db.SaveChangesAsync(ct);
        return setup;
    }

    public static string DefaultPrefix(TransactionTypeCode type) => type switch
    {
        TransactionTypeCode.PurchaseOrder => "PO",
        TransactionTypeCode.DirectPurchaseOrder => "DPO",
        TransactionTypeCode.Grn => "GRN",
        TransactionTypeCode.DirectGrn => "DGRN",
        TransactionTypeCode.SupplierReturn => "SRT",
        TransactionTypeCode.DamageNote => "DMG",
        TransactionTypeCode.StockAdjustment => "ADJ",
        TransactionTypeCode.SalesOrder => "SO",
        TransactionTypeCode.Dispatch => "DSP",
        TransactionTypeCode.Production => "PRD",
        TransactionTypeCode.SalesInvoice => "SINV",
        TransactionTypeCode.PurchaseInvoice => "PINV",
        TransactionTypeCode.Receipt => "RCP",
        TransactionTypeCode.PaymentVoucher => "PV",
        TransactionTypeCode.Expense => "EXP",
        TransactionTypeCode.SalaryRun => "SAL",
        TransactionTypeCode.JournalVoucher => "JV",
        _ => "DOC"
    };
}
