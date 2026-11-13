using System.Globalization;
using System.Text;

namespace Uicheck.Core.Host;

/// <summary>
/// The lock of the host: one host per site (decision 0002 B14). The lock is a file that
/// only the host holds open; the operating system frees it when the host dies, so the lock
/// of a dead host is taken over by the next one.
/// </summary>
public sealed class HostLock : IDisposable
{
    private readonly FileStream _stream;

    private HostLock(FileStream stream) => _stream = stream;

    /// <summary>
    /// Takes the lock of the site.
    /// </summary>
    /// <param name="paths">The paths of the site.</param>
    /// <param name="processId">The process number of this host.</param>
    /// <param name="pidFailed">True when the lock was free but the file of the process
    /// number could not be written: the lock is let go again.</param>
    /// <returns>The lock, or null when another host holds it or when the file of the
    /// process number could not be written.</returns>
    public static HostLock? TryAcquire(HostPaths paths, int processId, out bool pidFailed)
    {
        ArgumentNullException.ThrowIfNull(paths);

        pidFailed = false;
        FileStream? stream = null;
        try
        {
            stream = new FileStream(paths.LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            WritePid(stream, processId);
            if (!WritePidFile(paths.PidPath, processId))
            {
                // The clients find the host through that file: a host they cannot find
                // does not run, and the lock goes back.
                pidFailed = true;
                return null;
            }

            HostLock hostLock = new(stream);
            stream = null;
            return hostLock;
        }
        catch (IOException)
        {
            // Another host holds the lock. It cannot be read while it is held.
            return null;
        }
        finally
        {
            stream?.Dispose();
        }
    }

    /// <summary>
    /// The process number of the host that holds the lock, or zero when it is unknown.
    /// </summary>
    /// <param name="paths">The paths of the site.</param>
    /// <returns>The process number of the host that holds the lock.</returns>
    public static int RunningProcessId(HostPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        try
        {
            if (!File.Exists(paths.PidPath))
            {
                return 0;
            }

            string text = File.ReadAllText(paths.PidPath).Trim();
            return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int processId)
                ? processId
                : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _stream.Dispose();

    // The process number goes into the lock itself.
    private static void WritePid(FileStream stream, int processId)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(processId.ToString(CultureInfo.InvariantCulture));
        stream.SetLength(0);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    // The process number goes into a file of its own: the lock cannot be read while the
    // host holds it, a second host has to name the host it finds, and the clients watch
    // the host through it. False when the file could not be written.
    private static bool WritePidFile(string path, int processId)
    {
        try
        {
            File.WriteAllText(path, processId.ToString(CultureInfo.InvariantCulture));
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
