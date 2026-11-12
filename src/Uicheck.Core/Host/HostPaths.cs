using System.Security.Cryptography;
using System.Text;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Host;

/// <summary>
/// The paths of the state of one site: the lock of the host, the socket, the log and the
/// spills of the sessions (decision 0002 B4, B14).
/// </summary>
public sealed class HostPaths : IStatePaths
{
    /// <summary>
    /// The session used when the command line names none.
    /// </summary>
    public const string DefaultSession = "default";

    // The name of the lock file of the host in the state directory.
    private const string LockFileName = "host.lock";

    // The name of the file with the process number of the host.
    private const string PidFileName = "host.pid";

    // The name of the socket file of the host.
    private const string SocketFileName = "host.sock";

    // The name of the log file of the host.
    private const string LogFileName = "host.log";

    // The name of the file with the state of the login of the site.
    private const string StorageStateFileName = "storage-state.json";

    // The number of bytes of the hash of the state directory that the pipe name carries.
    private const int HashLength = 8;

    // The prefix of the pipe name on Windows.
    private const string PipePrefix = "uicheck-";

    // The number of bytes the path of a Unix socket may have: the size of sun_path.
    private const int MaxSocketPathBytes = 107;

    /// <summary>
    /// Starts the paths of the state of a site.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site.</param>
    /// <param name="site">The name of the site.</param>
    public HostPaths(string stateDirectory, string site)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(site);

        StateDirectory = NormaliseStateDirectory(stateDirectory);
        Site = site;
        LockPath = Path.Combine(StateDirectory, LockFileName);
        PidPath = Path.Combine(StateDirectory, PidFileName);
        SocketPath = Path.Combine(StateDirectory, SocketFileName);
        LogPath = Path.Combine(StateDirectory, LogFileName);
        StorageStatePath = Path.Combine(StateDirectory, StorageStateFileName);
        PipeName = OperatingSystem.IsWindows() ? PipePrefix + Hash(StateDirectory) : SocketPath;
        SocketPathTooLongMessage = SocketPathFits
            ? null
            : "state directory path too long for the host socket: " + StateDirectory;
    }

    /// <summary>
    /// The state directory of the site.
    /// </summary>
    public string StateDirectory { get; }

    /// <summary>
    /// The name of the site.
    /// </summary>
    public string Site { get; }

    /// <summary>
    /// The file that only one host holds at a time.
    /// </summary>
    public string LockPath { get; }

    /// <summary>
    /// The file with the process number of the host: the lock itself cannot be read while
    /// the host holds it.
    /// </summary>
    public string PidPath { get; }

    /// <summary>
    /// The socket file of the host (Unix).
    /// </summary>
    public string SocketPath { get; }

    /// <summary>
    /// The name the pipe API takes: the path of the socket on Unix, a hash of the state
    /// directory on Windows.
    /// </summary>
    public string PipeName { get; }

    /// <summary>
    /// The line the tool says when the path of the socket is too long for a Unix socket;
    /// null when the path fits.
    /// </summary>
    public string? SocketPathTooLongMessage { get; }

    /// <summary>
    /// The log of the host.
    /// </summary>
    public string LogPath { get; }

    /// <summary>
    /// The file with the state of the login of the site: the cookies of the user. It is a
    /// secret of the user alone, and it never reaches an answer, a spill or the log
    /// (decision 0002 B4).
    /// </summary>
    public string StorageStatePath { get; }
    /// <summary>
    /// The out directory of a session: the spills of that session.
    /// </summary>
    /// <param name="session">The name of the session.</param>
    /// <returns>The directory the spills go to.</returns>
    public string OutputDirectory(string session) =>
        Path.Combine(StateDirectory, "out", SafeName(session));

    /// <summary>
    /// The name of a session or a site as a directory name: it stays in its directory.
    /// </summary>
    /// <param name="name">The name to clean.</param>
    /// <returns>The name without a path in it.</returns>
    public static string SafeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return DefaultSession;
        }

        if (name is "." or "..")
        {
            return DefaultSession;
        }

        return name.Replace('/', '-').Replace('\\', '-');
    }

    // The state directory as the host works with it: the whole path, without the
    // separator at the end. A path that ends with a separator is followed by the look
    // at a link, so a link at the end of the path would pass for the directory itself.
    // The root of the path stays as it is: it has no separator to take away.
    internal static string NormaliseStateDirectory(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        string full = Path.GetFullPath(path);
        if (string.Equals(full, Path.GetPathRoot(full), StringComparison.Ordinal))
        {
            // The path is the root itself.
            return full;
        }

        return Path.TrimEndingDirectorySeparator(full);
    }

    // The hash of the state directory: the pipe name on Windows carries it.
    private static string Hash(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexStringLower(hash.AsSpan(0, HashLength));
    }

    // Tells whether the path of the socket fits the path of a Unix socket: the kernel
    // takes 107 bytes at most, and the pipe API refuses a longer one.
    private bool SocketPathFits =>
        OperatingSystem.IsWindows() || Encoding.UTF8.GetByteCount(SocketPath) <= MaxSocketPathBytes;
}
