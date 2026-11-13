using Uicheck.Core.Sites;

namespace Uicheck.Cli;

// The environment of the user as the process sees it: the core resolves the directories
// of the tool out of it (decision 0002 B4).
internal sealed class UserEnvironment : IUserEnvironment
{
    private UserEnvironment()
    {
    }

    // The one environment of the process.
    internal static UserEnvironment Instance { get; } = new();

    public string ApplicationData =>
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public string LocalApplicationData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public string? Variable(string name) => Environment.GetEnvironmentVariable(name);
}
