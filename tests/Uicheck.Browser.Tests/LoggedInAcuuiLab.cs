using Xunit;

namespace Uicheck.Browser.Tests;

// One logged-in lab with the acuui layer (site, host, browser) shared by the tests of a class.
public sealed class LoggedInAcuuiLab : IAsyncLifetime
{
    internal LabHost Lab { get; private set; } = null!;

    // No Build.Page in the profile: the layer gives the build of a screen it opens.
    public async ValueTask InitializeAsync() => Lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);

    public async ValueTask DisposeAsync() => await Lab.DisposeAsync();
}
