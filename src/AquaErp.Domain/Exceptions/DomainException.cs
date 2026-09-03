namespace AquaErp.Domain.Exceptions;

/// <summary>
/// Base for every expected business failure. Carries a stable code so the API can return a
/// machine-readable error instead of a flattened string, which is what makes a client able
/// to react to a specific condition rather than parsing English.
/// </summary>
public class DomainException : Exception
{
    public DomainException(string code, string message, IReadOnlyList<string>? details = null)
        : base(message)
    {
        Code = code;
        Details = details ?? [];
    }

    public string Code { get; }
    public IReadOnlyList<string> Details { get; }
}

public sealed class NotFoundException(string entity, object key)
    : DomainException("NOT_FOUND", $"{entity} with key {key} was not found.");

public sealed class ValidationFailedException(IReadOnlyList<string> errors)
    : DomainException("VALIDATION_FAILED", "One or more validation errors occurred.", errors);

public sealed class ForbiddenException(string message)
    : DomainException("FORBIDDEN", message);

/// <summary>
/// Raised when a document cannot post because a named GL slot has no account behind it.
/// The message names the exact slot, which is precisely what the legacy system could not do.
/// </summary>
public sealed class GlMappingMissingException(IReadOnlyList<string> missingSlots)
    : DomainException(
        "GL_MAPPING_MISSING",
        "The general ledger mapping is incomplete for this transaction.",
        missingSlots);

public sealed class PeriodClosedException(string period)
    : DomainException("PERIOD_CLOSED", $"Accounting period {period} is closed and cannot accept postings.");

public sealed class InsufficientStockException(IReadOnlyList<string> shortages)
    : DomainException("INSUFFICIENT_STOCK", "One or more items do not have enough stock.", shortages);

public sealed class InvalidDocumentStateException(string message)
    : DomainException("INVALID_DOCUMENT_STATE", message);

public sealed class DuplicateException(string message)
    : DomainException("DUPLICATE", message);
