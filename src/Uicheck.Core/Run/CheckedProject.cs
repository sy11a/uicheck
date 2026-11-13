namespace Uicheck.Core.Run;

// What the guard checked, for the copy: the whole path of the directory of the park, the
// bytes of the files of the root as they were read and checked (the copy writes these bytes,
// it never reads the files again), and the other files the copy takes, relative to the
// directory of the park, after the look at their names, kinds, owners and sizes.
internal sealed class CheckedProject
{
    // The whole path of the directory of the park.
    internal string Root { get; set; } = string.Empty;

    // The name and the checked bytes of each file of the root, the template and the lock file.
    internal List<KeyValuePair<string, byte[]>> RootFiles { get; } = [];

    // The parked tests: parked/*.cs.
    internal List<string> Tests { get; } = [];

    // The baselines beside them: parked/*.verified.png and parked/*.tree.verified.yml.
    internal List<string> Baselines { get; } = [];

    // The folder sources of nuget.config, each once: the copy makes each one, empty or not.
    internal List<string> Folders { get; } = [];

    // The packages of the folder sources of nuget.config: <folder>/*.nupkg.
    internal List<string> Packages { get; } = [];
}
