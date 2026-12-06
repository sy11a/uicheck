using System.Runtime.Versioning;

namespace Uicheck.Host.Tests;

// The sockets of the host that are still open, as Linux lists them: every socket bound to the path of the pipe, the
// listening one and every connection it accepted, carries that path in /proc/net/unix; a client end carries none.
internal static class ServerSockets
{
    // The number of open sockets bound to the path.
    [SupportedOSPlatform("linux")]
    public static int On(string socketPath)
    {
        return File.ReadLines("/proc/net/unix")
            .Skip(1)
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Count(fields => fields.Length >= 8 && string.Equals(fields[^1], socketPath, StringComparison.Ordinal));
    }
}
