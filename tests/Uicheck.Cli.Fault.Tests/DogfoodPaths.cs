namespace Uicheck.Cli.Fault.Tests;

// The directories of one run, handed to the adapter's setup.
internal sealed record DogfoodPaths(string Artifacts, string Work, string Vault, string Bin, string Transcript);
