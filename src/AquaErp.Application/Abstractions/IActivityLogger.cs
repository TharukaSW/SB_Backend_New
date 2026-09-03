namespace AquaErp.Application.Abstractions;

/// <summary>Writes the audit trail. Never throws, so a logging failure cannot fail a business action.</summary>
public interface IActivityLogger
{
    Task LogAsync(string action, string? entityName = null, long? entityId = null,
        string? documentNo = null, string? details = null, CancellationToken ct = default);
}
