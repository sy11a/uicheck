using Uicheck.Core.Host;

namespace Uicheck.Cli;

// The proof that the state directory belongs to the user that runs now (decision 0002
// B4): only the owner of a directory may give its ownership away, so the call below
// succeeds for the owner alone. It does not follow a link, it does not look at the mode
// and it does not care about the access lists of the directory.
internal sealed class StateDirectoryOwner : IStateDirectoryOwner
{
    // The proof of the process: one for all the calls of the program.
    internal static StateDirectoryOwner Instance { get; } = new();

    /// <inheritdoc/>
    public bool BelongsToCurrentUser(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        try
        {
            uint uid = Program.NativeMethods.Geteuid();
            if (Program.NativeMethods.Lchown(path, uid, uint.MaxValue) is 0)
            {
                // The directory is ours: the call changed nothing.
                return true;
            }

            // The call failed: the directory belongs to another user (EPERM) or the proof
            // itself failed. Either way the host does not run on it.
            return false;
        }
        catch (DllNotFoundException)
        {
            // The C library is not there: the proof is not possible, so the host does not
            // run on the directory.
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            // The C library has no lchown: the proof is not possible, so the host does
            // not run on the directory.
            return false;
        }
    }
}
