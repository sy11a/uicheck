using Uicheck.Fixture;

[assembly: CLSCompliant(false)]

namespace Uicheck.WindowsAcceptance.Host;

// The lab site for acceptance.ps1: FixtureServer on 127.0.0.1 with a free port. The base URL goes to stdout on one
// line, then the process serves until it is killed (the harness ends it with Stop-Process).
internal static class LabHost
{
    private static async Task<int> Main()
    {
        await using FixtureServer server = await FixtureServer.StartAsync(0, [], CancellationToken.None);
        await Console.Out.WriteLineAsync(server.BaseAddress.AbsoluteUri);
        await Console.Out.FlushAsync(CancellationToken.None);
        await Task.Delay(Timeout.InfiniteTimeSpan, TimeProvider.System, CancellationToken.None);
        return 0;
    }
}
