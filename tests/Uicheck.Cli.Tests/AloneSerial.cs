using Xunit;

namespace Uicheck.Cli.Tests;

// The tests that must run with no other test of this assembly at the same time: xUnit runs a collection that disables
// parallelization after the parallel ones, on its own.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AloneSerial
{
    public const string Name = "alone";
}
