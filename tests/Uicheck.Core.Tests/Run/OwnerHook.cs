using Uicheck.Core.Host;

namespace Uicheck.Core.Tests.Run;

// A proof of the owner that gives every path to the user and, at the n-th look at one path (1 = the first), runs one
// action and answers with the owner given. The guard asks the proof once at the look at the path and once on the
// open file; the copy asks again for each file it reads. So a test changes a file between the look and the open, or
// between the check and the copy, without a race:
// - a file of the root: call 1 = the look at the path, call 2 = on the open file (the file is open);
// - a file of parked/ or a package: call 1 = the look of the check, call 2 = the look of the copy (not open yet),
//   call 3 = on the open file of the copy.
// An action that throws is taken by the guard as a failed proof: Ran tells that the action ran to its end.
internal sealed class OwnerHook(string hooked, int call, Action action, uint ownerThen = OwnerHook.User) : IStateDirectoryOwner
{
    public const uint User = 1000;

    private int _calls;

    public uint CurrentUser => User;

    public bool Ran { get; private set; }

    public uint? OwnerOf(string path)
    {
        if (!string.Equals(path, hooked, StringComparison.Ordinal) || ++_calls != call)
        {
            return User;
        }

        action();
        Ran = true;
        return ownerThen;
    }

    // The look on the open file counts as a look at its path (the default of the interface proves nothing on an open
    // file and gives null): the calls above count both.
    public uint? OwnerOf(FileStream file, string path) => OwnerOf(path);
}
