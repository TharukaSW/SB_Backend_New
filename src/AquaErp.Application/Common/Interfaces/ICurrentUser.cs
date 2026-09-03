namespace AquaErp.Application.Common.Interfaces;

/// <summary>Ambient identity of the caller, resolved per request from the bearer token.</summary>
public interface ICurrentUser
{
    long? UserId { get; }
    string? Username { get; }
    string? FullName { get; }
    long? UserGroupId { get; }
    bool IsAdministrator { get; }
    bool IsAuthenticated { get; }
    string? IpAddress { get; }
}
