namespace Uicheck.Core.Tests.Output;

// A small deterministic generator with a fixed seed: the generated inputs are the same on every run.
internal sealed class Lcg(uint seed)
{
    private uint _state = seed;

    // The next number in [minimum, maximum).
    public int Next(int minimum, int maximum)
    {
        _state = unchecked((_state * 1664525u) + 1013904223u);
        return minimum + (int)((_state >> 8) % (uint)(maximum - minimum));
    }
}
