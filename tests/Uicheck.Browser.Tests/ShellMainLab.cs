using Xunit;

namespace Uicheck.Browser.Tests;

// One logged-in acuui lab whose fixture serves /Main (the shell of a stand), shared by the tests of a class. The profile
// asks for the shell by the flag of the open alone.
public sealed class ShellMainLab : IAsyncLifetime
{
    internal LabHost Lab { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);
        Lab.Fixture.ServesMainShell = true;
    }

    public async ValueTask DisposeAsync() => await Lab.DisposeAsync();
}
