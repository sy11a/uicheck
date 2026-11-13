using Uicheck.Core.Sites;

namespace Uicheck.Testing;

// The environment of the user as the test process sees it: the core resolves the
// directories of the tool out of it, the same way the executable does (decision 0002 B4).
internal sealed class TestEnvironment : IUserEnvironment
{
    private TestEnvironment()
    {
    }

    // The one environment of the process.
    internal static TestEnvironment Instance { get; } = new();

    public string ApplicationData =>
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public string LocalApplicationData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public string? Variable(string name) => Environment.GetEnvironmentVariable(name);
}
