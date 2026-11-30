using Xunit;

namespace Uicheck.Browser.Tests;

// One logged-in lab (site, host, browser) shared by the tests of a class.
public sealed class LoggedInLab : IAsyncLifetime
{
    internal LabHost Lab { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Lab = await LabHost.StartAsync(login: true);

    public async ValueTask DisposeAsync() => await Lab.DisposeAsync();
}
