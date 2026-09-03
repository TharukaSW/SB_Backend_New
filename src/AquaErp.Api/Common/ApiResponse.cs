using AquaErp.Domain.Common;
using Microsoft.AspNetCore.Mvc;

namespace AquaErp.Api.Common;

/// <summary>
/// The single response envelope every endpoint returns.
///
/// A failure always carries a stable code alongside the message. The system this replaces
/// flattened every failure into SQL error 50000 plus English text, so a client could not tell
/// a missing GL mapping from a deadlock. Here the client can branch on ErrorCode and the
/// details array carries the specifics, such as which slots are unmapped or which items are short.
/// </summary>
public sealed class ApiResponse<T>
{
    public bool Success { get; init; }
    public T? Data { get; init; }
    public string? ErrorCode { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<string> Details { get; init; } = [];

    public static ApiResponse<T> Ok(T data, string? message = null)
        => new() { Success = true, Data = data, Message = message };

    public static ApiResponse<T> Fail(string code, string message, IReadOnlyList<string>? details = null)
        => new() { Success = false, ErrorCode = code, Message = message, Details = details ?? [] };
}

public sealed class ApiResponse
{
    public bool Success { get; init; }
    public string? ErrorCode { get; init; }
    public string? Message { get; init; }
    public IReadOnlyList<string> Details { get; init; } = [];

    public static ApiResponse Ok(string? message = null) => new() { Success = true, Message = message };

    public static ApiResponse Fail(string code, string message, IReadOnlyList<string>? details = null)
        => new() { Success = false, ErrorCode = code, Message = message, Details = details ?? [] };
}

public static class ResultExtensions
{
    /// <summary>
    /// Maps a domain result onto an HTTP response. The status code is derived from the error
    /// code so clients get a meaningful status without every controller repeating the mapping.
    /// </summary>
    public static IActionResult ToActionResult(this Result result, string? successMessage = null)
        => result.IsSuccess
            ? new OkObjectResult(ApiResponse.Ok(successMessage))
            : new ObjectResult(ApiResponse.Fail(result.ErrorCode!, result.ErrorMessage!, result.Details))
            {
                StatusCode = StatusFor(result.ErrorCode!)
            };

    public static IActionResult ToActionResult<T>(this Result<T> result, string? successMessage = null)
        => result.IsSuccess
            ? new OkObjectResult(ApiResponse<T>.Ok(result.Value!, successMessage))
            : new ObjectResult(ApiResponse<T>.Fail(result.ErrorCode!, result.ErrorMessage!, result.Details))
            {
                StatusCode = StatusFor(result.ErrorCode!)
            };

    private static int StatusFor(string errorCode) => errorCode switch
    {
        "NOT_FOUND" => StatusCodes.Status404NotFound,
        "FORBIDDEN" or "NOT_AUTHORISED_FOR_LEVEL" => StatusCodes.Status403Forbidden,
        "UNAUTHENTICATED" => StatusCodes.Status401Unauthorized,
        "INVALID_CREDENTIALS" or "ACCOUNT_LOCKED" or "ACCOUNT_INACTIVE"
            or "GROUP_INACTIVE" or "INVALID_REFRESH_TOKEN" => StatusCodes.Status401Unauthorized,
        "DUPLICATE" or "IN_USE" or "ALREADY_REVERSED" or "ALREADY_APPROVED"
            or "ALREADY_REJECTED" or "ALREADY_IN_APPROVAL" => StatusCodes.Status409Conflict,
        // Everything else is a request the caller can fix: bad input, wrong document state,
        // missing configuration, insufficient stock.
        _ => StatusCodes.Status400BadRequest
    };
}
