namespace Uicheck.Fixture;

// Tiny deterministic generator for fixture content (not security related).
internal sealed class SplitMix64(ulong seed)
{
    private ulong _state = seed;

    public ulong NextUInt64()
    {
        _state = unchecked(_state + 0x9E3779B97F4A7C15UL);
        ulong z = _state;
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }

    public int NextInt(int min, int maxExclusive) =>
        (int)(min + (long)(NextUInt64() % (ulong)((long)maxExclusive - min)));

    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));
}
