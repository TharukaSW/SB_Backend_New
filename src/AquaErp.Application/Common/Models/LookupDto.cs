namespace AquaErp.Application.Common.Models;

/// <summary>Minimal shape for dropdowns so list screens do not ship whole entities.</summary>
public record LookupDto(long Id, string Code, string Name);

public record LookupWithValueDto(long Id, string Code, string Name, decimal Value);

/// <summary>
/// Reason accompanying a cancel, reopen or reverse. Shared by every document type, because a
/// destructive action should never be recorded without saying why.
/// </summary>
public record CancelDocumentRequest(string Reason);
