namespace Uicheck.Core.Park;

// The address of a step as a parked test replays it. A ref names an element of the table of
// the session, and a parked test has no session: the replay of ref:eN could never resolve.
// The journal holds the locator the ref stood for, and the css address of it resolves the
// same element without a session. Every other address is replayed as the agent typed it.
internal static class RefAddress
{
    // The prefix of a ref address, as the resolver reads it.
    private const string RefPrefix = "ref:";

    // The prefix of a css address: the resolver passes the rest to the page verbatim.
    private const string CssPrefix = "css:";

    // The arguments of a step whose first argument is the address, the ref replaced; null
    // when the address is a ref and the journal holds no locator for it.
    internal static IReadOnlyList<string>? Args(ParkStep step)
    {
        if (step.Args.Count is 0)
        {
            return step.Args;
        }

        string? address = Of(step, step.Args[0]);
        if (address is null)
        {
            return null;
        }

        string[] args = [.. step.Args];
        args[0] = address;
        return args;
    }

    // The address of the step for the replay: a ref becomes the css address of the locator of
    // the journal; null when the address is a ref and the journal holds no locator for it.
    internal static string? Of(ParkStep step, string address)
    {
        if (!address.StartsWith(RefPrefix, StringComparison.Ordinal))
        {
            return address;
        }

        return string.IsNullOrWhiteSpace(step.Locator) ? null : CssPrefix + step.Locator;
    }
}
