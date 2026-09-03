namespace AquaErp.Application.Common.Interfaces;

/// <summary>
/// Indirection over the clock so salary periods, attendance and document dates can be tested
/// deterministically. Local time is the factory time zone, not the server time zone.
/// </summary>
public interface IDateTimeProvider
{
    DateTime UtcNow { get; }
    DateTime Now { get; }
    DateOnly Today { get; }
}
