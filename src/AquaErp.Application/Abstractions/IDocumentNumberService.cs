using AquaErp.Domain.Enums;

namespace AquaErp.Application.Abstractions;

/// <summary>
/// Allocates the next document number for a transaction type. Must be called inside the
/// same database transaction as the document insert; the counter row is taken under an
/// update lock so concurrent saves cannot collide on a number.
/// </summary>
public interface IDocumentNumberService
{
    Task<string> NextAsync(TransactionTypeCode type, DateOnly documentDate, CancellationToken ct = default);
}
