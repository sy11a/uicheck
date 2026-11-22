using Uicheck.Core.Park;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// The lock of one check id (review of S3, finding 2): <state>/checks/<id>.run.lock, opened with
// no sharing for the whole run (the pattern of asks.lock and of the run lock). A second run of
// the same id finds it held and runs nothing: two runs never share the sessions check-<id>-<n>.
// The name never meets checks.lock of the fact index: an id holds no dot.
internal sealed class CheckLock : IDisposable
{
    // The mode of a directory of the user alone.
    private const UnixFileMode OwnerOnlyDirectory =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly FileStream _stream;

    private CheckLock(FileStream stream) => _stream = stream;

    // Takes the lock of the check id; null when another run holds it. Any other failure of the
    // disk throws.
    internal static CheckLock? TryTake(string stateDirectory, string id)
    {
        string directory = MakeDirectory(stateDirectory);
        string path = Path.Combine(directory, id + ".run.lock");
        if (ParkFile.IsLink(path))
        {
            throw new IOException("a link stands where the lock of the check goes");
        }

        try
        {
            return new CheckLock(new FileStream(path, AskStore.LockOptions()));
        }
        catch (IOException exception) when (AskStore.IsHeld(exception))
        {
            return null;
        }
    }

    // The directory of the checks, <state>/checks, for the user alone: made when missing, never
    // a link. The path.
    internal static string MakeDirectory(string stateDirectory)
    {
        string directory = Path.Combine(stateDirectory, "checks");
        if (ParkFile.IsLink(directory))
        {
            throw new IOException("a link stands where the directory of the checks goes");
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, OwnerOnlyDirectory);
            File.SetUnixFileMode(directory, OwnerOnlyDirectory);
        }

        return directory;
    }

    // Lets the lock go; the file stays (an empty file, opened again by the next run).
    public void Dispose() => _stream.Dispose();
}
