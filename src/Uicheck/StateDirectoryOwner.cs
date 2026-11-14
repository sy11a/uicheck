using System.Runtime.InteropServices;
using Uicheck.Core.Host;

namespace Uicheck.Cli;

// The owner of the state directory (decision 0002 B4): only the owner of a directory may
// change it, so the owner of the directory is the user that runs now. The core does not
// ask the process about itself: the layer that owns the process reads the owner and
// gives it to the guard.
internal sealed class StateDirectoryOwner : IStateDirectoryOwner
{
    // The descriptor of the directory of the process: the call takes the path of it.
    private const int AtFdcwd = -100;

    // The flag of the call that does not follow a link: the owner of a link is the owner
    // of the link itself.
    private const int AtSymlinkNoFollow = 0x100;

    // The flag of the call that reads the file of the descriptor itself, with an empty path.
    private const int AtEmptyPath = 0x1000;

    // The bit of the mask that asks for the owner of the path.
    private const uint StatxUid = 0x00000008;

    // The proof of the process: one for all the calls of the program.
    internal static StateDirectoryOwner Instance { get; } = new();

    /// <inheritdoc/>
    public uint CurrentUser
    {
        get
        {
            if (!OperatingSystem.IsLinux())
            {
                // The owner of a path is a number of a Unix system alone.
                return 0;
            }

            try
            {
                return Program.NativeMethods.Geteuid();
            }
            catch (DllNotFoundException)
            {
                // The C library is not there: there is no user to prove.
                return 0;
            }
            catch (EntryPointNotFoundException)
            {
                // The C library has no geteuid: there is no user to prove.
                return 0;
            }
        }
    }

    /// <inheritdoc/>
    public uint? OwnerOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!OperatingSystem.IsLinux())
        {
            // Only Linux has the call that reads the owner of a path without following a
            // link: without it the owner cannot be read, and the guard refuses the
            // directory.
            return null;
        }

        return Read(() =>
        {
            StatxBuffer buffer = new();
            int result = Program.NativeMethods.Statx(AtFdcwd, path, AtSymlinkNoFollow, StatxUid, ref buffer);
            return (result, buffer);
        });
    }

    /// <inheritdoc/>
    public uint? OwnerOf(FileStream file, string path)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(path);

        SafeHandle handle = file.SafeFileHandle;
        if (!OperatingSystem.IsLinux() || handle.IsInvalid || handle.IsClosed)
        {
            // Only Linux reads the owner of an open file here: no proof elsewhere.
            return null;
        }

        // The owner of the file of the descriptor itself (an empty path): a read, never a
        // write, so not even the change time of the file moves.
        return Read(() =>
        {
            StatxBuffer buffer = new();
            int result = Program.NativeMethods.Statx(handle, string.Empty, AtEmptyPath, StatxUid, ref buffer);
            return (result, buffer);
        });
    }

    // One call that reads an owner: the owner, or null when the call failed, said nothing
    // about the owner, or is not there at all.
    private static uint? Read(Func<(int Result, StatxBuffer Buffer)> call)
    {
        try
        {
            (int result, StatxBuffer buffer) = call();
            if (result is not 0)
            {
                // The call failed: the owner could not be read.
                return null;
            }

            if ((buffer.Mask & StatxUid) is 0)
            {
                // The call says nothing about the owner.
                return null;
            }

            return buffer.Uid;
        }
        catch (DllNotFoundException)
        {
            // The C library is not there: the owner could not be read.
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            // The C library has no statx: the owner could not be read.
            return null;
        }
    }
}
