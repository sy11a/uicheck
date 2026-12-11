using Xunit;

namespace Uicheck.Browser.Tests;

// One logged-in lab whose layer opens the frames shell of a screen with a frame of its own (ShellFrameLayer), shared by the
// tests of a class.
public sealed class ShellFrameLab : IAsyncLifetime
{
    internal LabHost Lab { get; private set; } = null!;

    internal ShellFrameLayer Layer { get; } = new();

    public async ValueTask InitializeAsync() =>
        Lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer));

    public async ValueTask DisposeAsync() => await Lab.DisposeAsync();
}
