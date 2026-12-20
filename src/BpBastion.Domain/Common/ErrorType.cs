namespace BpBastion.Domain.Common;

/// <summary>
/// Category of an expected failure. The API maps it to an HTTP status (see ADR 0005).
/// </summary>
public enum ErrorType
{
    Validation = 1,
    NotFound = 2,
    Conflict = 3,
    Unauthorized = 4,
}
