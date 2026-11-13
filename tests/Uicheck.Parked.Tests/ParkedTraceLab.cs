using Uicheck.Testing;

namespace Uicheck.Parked.Tests;

// The parked test of the trace tests, shaped as uicheck park writes one: a class of the name rule with its one
// test method <Class>Async. The method sets a field of the lab page and reads it back with the get helper; a wrong
// expectation fails it with the helper's own line.
internal sealed class ParkedTraceLab : ParkedTest
{
    // The text the method writes into the field and the line the get command gives for it.
    public const string Text = "field text";

    public const string Line = "p\"field text\"";

    // The own line of a test that fails without a step: the trace runs, no page is opened.
    public const string Own = "own failure";

    protected override string Site => "lab";

    public async Task ParkedTraceLabAsync(string expected)
    {
        await OpenAsync("/");
        await SetAsync("css:#desc", Text);
        await ExpectGetAsync(expected, "css:#desc");
    }

    // A test method off the name rule (not <Class>Async): a mark (no page, so it does nothing), then it fails with
    // its own line.
    public async Task OffTheRuleAsync()
    {
        await MarkAsync();
        NUnit.Framework.Assert.Fail(Own);
    }

    // Parked tests whose class is a device name of Windows in another case, and of the name rule otherwise: each
    // marks, then fails with the own line. Nested, so that no file of the repository has a device name.
    internal sealed class Con : ParkedTest
    {
        protected override string Site => "lab";

        public async Task ConAsync()
        {
            await MarkAsync();
            NUnit.Framework.Assert.Fail(Own);
        }
    }

    internal sealed class Lpt9 : ParkedTest
    {
        protected override string Site => "lab";

        public async Task Lpt9Async()
        {
            await MarkAsync();
            NUnit.Framework.Assert.Fail(Own);
        }
    }
}
