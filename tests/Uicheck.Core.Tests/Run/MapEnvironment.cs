using Uicheck.Core.Sites;

namespace Uicheck.Core.Tests.Run;

// The environment of the user from a map: the variables, and the two folders of Windows.
internal sealed class MapEnvironment : IUserEnvironment
{
    private readonly Dictionary<string, string> _variables = [with(StringComparer.Ordinal)];

    public string ApplicationData { get; init; } = string.Empty;

    public string LocalApplicationData { get; init; } = string.Empty;

    public string this[string name]
    {
        set => _variables[name] = value;
    }

    public string? Variable(string name) => _variables.GetValueOrDefault(name);

    public void Remove(string name) => _variables.Remove(name);
}
