namespace Uicheck.Cli.Fault.Tests;

// What the adapter's setup returns: the launcher of the tool under test and the environment of every child.
internal sealed record DogfoodTool(string Launcher, IReadOnlyDictionary<string, string> Environment);
