using Xunit;

namespace Uicheck.Browser.Tests;

// One logged-in lab with the acuui layer whose site is in the virtual directory /AcuDemo/ of the fixture (#129).
public sealed class AcuuiVirtualDirectoryLab : IAsyncLifetime
{
    internal LabHost Lab { get; private set; } = null!;

    public async ValueTask InitializeAsync() =>
        Lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(BasePath: "/AcuDemo/"));

    public async ValueTask DisposeAsync() => await Lab.DisposeAsync();
}
