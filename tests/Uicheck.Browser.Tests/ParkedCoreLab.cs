using Xunit;

namespace Uicheck.Browser.Tests;

// One logged-in lab of the core addresses, with its sites.json and the variables of the process, shared
// by the tests of a class.
public sealed class ParkedCoreLab : IAsyncLifetime
{
    internal ParkedWorld World { get; private set; } = null!;

    public async ValueTask InitializeAsync() => World = await ParkedWorld.StartAsync(acuui: false);

    public async ValueTask DisposeAsync() => await World.DisposeAsync();
}
