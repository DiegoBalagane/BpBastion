namespace BpBastion.Domain.Common;

/// <summary>
/// Outcome of an operation that can fail in an expected way. Unexpected failures are exceptions.
/// </summary>
public class Result
{
    private static readonly Result SuccessResult = new(null);

    private readonly Error? _error;

    protected Result(Error? error) => _error = error;

    public bool IsSuccess => _error is null;

    public bool IsFailure => !IsSuccess;

    public Error Error => _error ?? throw new InvalidOperationException("A successful result has no error.");

    public static Result Success() => SuccessResult;

    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error);
    }

    public static Result<TValue> Success<TValue>(TValue value) => Result<TValue>.FromValue(value);

    public static Result<TValue> Failure<TValue>(Error error) => Result<TValue>.FromError(error);

    public static implicit operator Result(Error error) => Failure(error);
}

/// <summary>
/// Outcome carrying a value on success.
/// </summary>
public sealed class Result<TValue> : Result
{
    private readonly TValue? _value;

    private Result(TValue value)
        : base(null) => _value = value;

    private Result(Error error)
        : base(error)
    {
    }

    public TValue Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value.");

    internal static Result<TValue> FromValue(TValue value) => new(value);

    internal static Result<TValue> FromError(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<TValue>(error);
    }

    public static implicit operator Result<TValue>(TValue value) => FromValue(value);

    public static implicit operator Result<TValue>(Error error) => FromError(error);
}
