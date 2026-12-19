namespace BpBastion.SeedGenerator;

/// <summary>
/// SplitMix64 with Box-Muller normals. Own implementation on purpose: the sequence is fixed by this code,
/// not by a runtime's <see cref="Random"/> algorithm, so a seed yields the same data on every host and release.
/// </summary>
internal sealed class SeedRandom(ulong seed)
{
    private ulong _state = seed;

    public static ulong HashName(string text)
    {
        // FNV-1a 64-bit over UTF-16 code units.
        var hash = 14695981039346656037UL;
        foreach (var ch in text)
        {
            hash = (hash ^ ch) * 1099511628211UL;
        }

        return hash;
    }

    /// <summary>Uniform in [0, 1).</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    /// <summary>Normal with the given standard deviation; always consumes exactly two uniform draws.</summary>
    public double NextGaussian(double standardDeviation)
    {
        var u1 = 1.0 - NextDouble(); // (0, 1]: log is finite
        var u2 = NextDouble();
        return standardDeviation * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    /// <summary>Uniform integer in [minInclusive, maxInclusive].</summary>
    public int NextInt(int minInclusive, int maxInclusive) =>
        minInclusive + (int)(NextDouble() * (maxInclusive - minInclusive + 1));

    private ulong NextUInt64()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
