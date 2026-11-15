using System.Runtime.InteropServices;

[assembly: CLSCompliant(false)]

namespace Uicheck.Fixture.Host;

// The process: SIGINT and SIGTERM end it like POST /stop on the control port (FixtureHost.RunAsync).
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        using CancellationTokenSource stop = new();
        using PosixSignalRegistration sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });
        using PosixSignalRegistration sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            stop.Cancel();
        });
        return await FixtureHost.RunAsync(args, Console.Out, Console.Error, stop.Token).ConfigureAwait(false);
    }
}
