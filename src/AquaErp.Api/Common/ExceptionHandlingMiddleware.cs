using System.Text.Json;
using AquaErp.Domain.Exceptions;
using Microsoft.Data.SqlClient;

namespace AquaErp.Api.Common;

/// <summary>
/// Last line of defence: turns anything that escapes a service into the same envelope every
/// endpoint uses.
///
/// Two things are deliberate. Expected business failures keep their code so a client can react
/// to the specific condition. Unexpected failures return a generic message and a correlation id,
/// while the detail goes to the log, so raw SQL text never reaches the browser the way it did
/// in the system this replaces.
/// </summary>
public sealed class ExceptionHandlingMiddleware(
    RequestDelegate next,
    ILogger<ExceptionHandlingMiddleware> logger,
    IHostEnvironment environment)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex)
        {
            await HandleAsync(context, ex);
        }
    }

    private async Task HandleAsync(HttpContext context, Exception exception)
    {
        var correlationId = context.TraceIdentifier;

        var (status, code, message, details) = exception switch
        {
            DomainException domain => (
                StatusFor(domain.Code),
                domain.Code,
                domain.Message,
                domain.Details),

            // A unique index violation is a duplicate the user can fix, not a server fault.
            SqlException sql when sql.Number is 2601 or 2627 => (
                StatusCodes.Status409Conflict,
                "DUPLICATE",
                "A record with the same key already exists.",
                (IReadOnlyList<string>)[]),

            // Foreign key violation: something is still referenced.
            SqlException sql when sql.Number == 547 => (
                StatusCodes.Status409Conflict,
                "IN_USE",
                "This record is referenced by other data and cannot be changed or removed.",
                (IReadOnlyList<string>)[]),

            SqlException sql when sql.Number == 1205 => (
                StatusCodes.Status409Conflict,
                "DEADLOCK",
                "The operation clashed with another user. Please try again.",
                (IReadOnlyList<string>)[]),

            OperationCanceledException => (
                HttpStatus.ClientClosedRequest,
                "CANCELLED",
                "The request was cancelled.",
                (IReadOnlyList<string>)[]),

            _ => (
                StatusCodes.Status500InternalServerError,
                "UNEXPECTED_ERROR",
                $"An unexpected error occurred. Quote reference {correlationId} when reporting it.",
                (IReadOnlyList<string>)[])
        };

        if (status >= 500)
        {
            logger.LogError(exception,
                "Unhandled exception on {Method} {Path}. Correlation {CorrelationId}",
                context.Request.Method, context.Request.Path, correlationId);
        }
        else
        {
            logger.LogWarning(
                "Request failed on {Method} {Path} with {Code}: {Message}",
                context.Request.Method, context.Request.Path, code, message);
        }

        if (context.Response.HasStarted)
        {
            // The response is already on the wire; nothing useful can be added to it.
            return;
        }

        // Outside production the developer gets the real exception text to work with.
        var payload = ApiResponse.Fail(
            code,
            message,
            environment.IsProduction() || details.Count > 0
                ? details
                : [exception.Message]);

        context.Response.Clear();
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";

        await context.Response.WriteAsync(JsonSerializer.Serialize(payload,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    private static int StatusFor(string code) => code switch
    {
        "NOT_FOUND" => StatusCodes.Status404NotFound,
        "FORBIDDEN" => StatusCodes.Status403Forbidden,
        "DUPLICATE" => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest
    };
}

file static class HttpStatus
{
    /// <summary>Not in StatusCodes; the client hung up before the response was written.</summary>
    public const int ClientClosedRequest = 499;
}
