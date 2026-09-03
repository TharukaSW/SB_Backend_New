namespace AquaErp.Domain.Common;

/// <summary>
/// Explicit success/failure carrier used by application services so that expected
/// business failures never travel as exceptions. Every failure carries a stable
/// machine-readable code plus a human message.
/// </summary>
public sealed class Result
{
    private Result(bool ok, string? code, string? message, IReadOnlyList<string>? details)
    {
        IsSuccess = ok; ErrorCode = code; ErrorMessage = message; Details = details ?? [];
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public string? ErrorCode { get; }
    public string? ErrorMessage { get; }
    public IReadOnlyList<string> Details { get; }

    public static Result Success() => new(true, null, null, null);
    public static Result Fail(string code, string message, IReadOnlyList<string>? details = null)
        => new(false, code, message, details);
}

public sealed class Result<T>
{
    private Result(bool ok, T? value, string? code, string? message, IReadOnlyList<string>? details)
    {
        IsSuccess = ok; Value = value; ErrorCode = code; ErrorMessage = message; Details = details ?? [];
    }

    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public T? Value { get; }
    public string? ErrorCode { get; }
    public string? ErrorMessage { get; }
    public IReadOnlyList<string> Details { get; }

    public static Result<T> Success(T value) => new(true, value, null, null, null);
    public static Result<T> Fail(string code, string message, IReadOnlyList<string>? details = null)
        => new(false, default, code, message, details);
}
