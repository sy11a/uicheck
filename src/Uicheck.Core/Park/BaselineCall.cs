using System.Globalization;

namespace Uicheck.Core.Park;

// The tree and shot steps the command line marks: the helper compares the region or the
// element with the baseline of the step, named step<n>. Page text never enters the source
// through them: the journal holds no baseline, only the address.
internal static class BaselineCall
{
    // The name of the tree command in the fixed list.
    internal const string Tree = "tree";

    // The name of the shot command in the fixed list.
    internal const string Shot = "shot";

    // The call of a marked tree step.
    internal static StepCall TreeOf(ParkStep step) => Of(step, Tree, "ExpectTreeAsync");

    // The call of a marked shot step.
    internal static StepCall ShotOf(ParkStep step) => Of(step, Shot, "ExpectShotAsync");

    // The name of the baseline of a step.
    internal static string BaselineName(int number) =>
        "step" + number.ToString(CultureInfo.InvariantCulture);

    // The call of a marked step: its address and the name of its baseline.
    private static StepCall Of(ParkStep step, string command, string method)
    {
        if (step.Args.Count is 0)
        {
            return StepCall.Unreadable(step);
        }

        string? address = RefAddress.Of(step, step.Args[0]);
        if (address is null)
        {
            return StepCall.NoLocator(step);
        }

        string? call = new CallText(method).Text(address).Text(BaselineName(step.Number)).Build();
        return StepCall.Of(step, command, call, isAssert: true);
    }
}
