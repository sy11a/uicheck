using System.Runtime.CompilerServices;
using Uicheck.Testing;

namespace Uicheck.Parked.Tests;

// The environment variables of the process that the helpers read: set for a test, put back after it.
internal sealed class ParkedEnv : IDisposable
{
    private const string PlaywrightTestName = "Microsoft.Playwright.NUnit.PlaywrightTest";

    private static readonly string[] _names =
    [
        "UICHECK_CONFIG_DIR", "UICHECK_STATE_DIR", "UICHECK_SITE", "UICHECK_TRACE_DIR", "XDG_CONFIG_HOME", "XDG_STATE_HOME",
        "HOME",
    ];

    private readonly Dictionary<string, string?> _saved = [with(StringComparer.Ordinal)];

    public ParkedEnv()
    {
        foreach (string name in _names)
        {
            _saved[name] = Environment.GetEnvironmentVariable(name);
        }
    }

    public ParkedEnv Set(string name, string? value)
    {
        Environment.SetEnvironmentVariable(name, value);
        return this;
    }

    // Nothing of the user is left: no variable, no home. The driver of Playwright starts with the first
    // use of the page-test base and takes the environment of that moment, so the base is started
    // before the variables go. (By name: this tier names no Playwright symbol.)
    public ParkedEnv Clear()
    {
        for (Type? type = typeof(ParkedTest).BaseType; type is not null; type = type.BaseType)
        {
            if (string.Equals(type.FullName, PlaywrightTestName, StringComparison.Ordinal))
            {
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            }
        }

        foreach (string name in _names)
        {
            Environment.SetEnvironmentVariable(name, value: null);
        }

        return this;
    }

    public void Dispose()
    {
        foreach (KeyValuePair<string, string?> pair in _saved)
        {
            Environment.SetEnvironmentVariable(pair.Key, pair.Value);
        }
    }
}
