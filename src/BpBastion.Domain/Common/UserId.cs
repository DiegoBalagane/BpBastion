namespace BpBastion.Domain.Common;

/// <summary>
/// Identifier of the authenticated owner of the data. Every aggregate and query is scoped by it.
/// </summary>
public readonly record struct UserId(Guid Value)
{
    public bool IsEmpty => Value == Guid.Empty;

    public override string ToString() => Value.ToString();
}
