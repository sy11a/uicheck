using System.Runtime.Versioning;
using System.Security.Cryptography;
using Uicheck.Core.Host;

namespace Uicheck.Host.Tests;

// A short state directory for a test: a Unix socket path is limited to 107 bytes, so the
// directory sits directly under /tmp on Unix. Mode 0700; deleted on dispose.
internal sealed class TempState : IDisposable
{
    public TempState()
    {
        string name = "uct-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));
        Path = OperatingSystem.IsWindows()
            ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), name)
            : System.IO.Path.Combine("/tmp", name);
        Paths = new HostPaths(Path, "default");
    }

    public string Path { get; }

    public HostPaths Paths { get; }

    // Makes the directory ahead of the host, owner-only.
    public void Create()
    {
        if (OperatingSystem.IsWindows())
        {
            _ = Directory.CreateDirectory(Path);
            return;
        }

        CreateOwnerOnly();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
            // A test directory that stays is not a failure of the test.
        }
    }

    [UnsupportedOSPlatform("windows")]
    private void CreateOwnerOnly() =>
        _ = Directory.CreateDirectory(Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
}
