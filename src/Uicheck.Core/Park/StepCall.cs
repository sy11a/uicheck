using System.Globalization;

namespace Uicheck.Core.Park;

// The call one step of a journal becomes in a parked test: a replay, an assert, nothing
// (the step is skipped), or the line that refuses the whole test.
internal sealed record StepCall(string? Call, string Command, bool IsAssert, string? Error)
{
    // The step has no call in a parked test.
    internal static StepCall Skip { get; } = new(Call: null, Command: string.Empty, IsAssert: false, Error: null);

    // The call of a step; null text means a literal of it was too long.
    internal static StepCall Of(ParkStep step, string command, string? call, bool isAssert) =>
        call is null ? TooLong(step) : new(call, command, isAssert, Error: null);

    // The refusal of a step with a text over the limit of a literal.
    internal static StepCall TooLong(ParkStep step) =>
        Refused(string.Create(CultureInfo.InvariantCulture, $"step {step.Number} too long"));

    // The refusal of a step whose answer the park cannot read.
    internal static StepCall Unreadable(ParkStep step) =>
        Refused(string.Create(CultureInfo.InvariantCulture, $"step {step.Number} has an answer park cannot read"));

    // The refusal of a step addressed by a ref whose locator the journal does not hold.
    internal static StepCall NoLocator(ParkStep step) =>
        Refused(string.Create(CultureInfo.InvariantCulture, $"step {step.Number} ref has no locator in the journal"));

    // The refusal of the whole test.
    private static StepCall Refused(string error) =>
        new(Call: null, Command: string.Empty, IsAssert: false, error);
}
