using Xunit;

namespace Uicheck.Browser.Tests;

// The tests of the parked-test helpers share the environment variables of the process
// (UICHECK_CONFIG_DIR, UICHECK_STATE_DIR, UICHECK_SITE): one group of tests, never in parallel.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ParkedSerial
{
    public const string Name = "parked-tests";
}
