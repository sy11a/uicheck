using Xunit;

namespace Uicheck.Browser.Tests;

// The lab of ShellMainLab whose profile asks for the shell by default (openShell).
public sealed class ShellMainProfileLab : IAsyncLifetime
{
    internal LabHost Lab { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true, shape: profile => profile with { OpenShell = true });
        Lab.Fixture.ServesMainShell = true;
    }

    public async ValueTask DisposeAsync() => await Lab.DisposeAsync();
}
