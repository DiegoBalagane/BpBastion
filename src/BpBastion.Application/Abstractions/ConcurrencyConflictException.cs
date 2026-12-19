namespace BpBastion.Application.Abstractions;

/// <summary>
/// A save lost a race with another write (stale RowVersion or a unique index hit by a concurrent insert).
/// The API maps it to 409; the caller may reload and retry.
/// </summary>
public sealed class ConcurrencyConflictException : Exception
{
    public ConcurrencyConflictException()
        : base("The data was changed by another request.")
    {
    }

    public ConcurrencyConflictException(string message)
        : base(message)
    {
    }

    public ConcurrencyConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
