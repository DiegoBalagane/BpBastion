namespace BpBastion.Domain.Analysis;

/// <summary>
/// Stable identifier of a detector (e.g. <c>critical-threshold</c>): lowercase kebab-case, persisted with every alert.
/// Detector ids are code constants, so an invalid id is a programming error and throws.
/// </summary>
public readonly record struct DetectorId
{
    public const int MaxLength = 64;

    public DetectorId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value.Length > MaxLength
            || value[0] == '-'
            || value[^1] == '-'
            || !value.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
        {
            throw new ArgumentException("Detector id must be lowercase kebab-case.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public override string ToString() => Value;
}
