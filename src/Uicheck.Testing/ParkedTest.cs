using Microsoft.Playwright.NUnit;

[assembly: CLSCompliant(true)]

namespace Uicheck.Testing;

/// <summary>
/// The base of a parked test: a check the agent parked turns into an NUnit test that drives
/// the page of a site through Playwright (decision 0002 B11).
/// </summary>
[CLSCompliant(false)]
public abstract class ParkedTest : PageTest
{
    /// <summary>
    /// The name of the site profile the parked test runs against.
    /// </summary>
    protected abstract string Site { get; }
}
