using Uicheck.Core.Host;
using Uicheck.Core.Park;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// One test's world: a temp root with a state directory (where the journal and the out directory live) and a
// directory of the park, both made. The root is outside any git work tree, or the test is skipped.
internal sealed class ParkWorld : IDisposable
{
    public const string Site = "lab";

    public const string Session = "s";

    private readonly TempDirectory _temp = new();

    public ParkWorld()
    {
        _ = Directory.CreateDirectory(Root);
        _ = Directory.CreateDirectory(State);
        _ = Directory.CreateDirectory(ParkDir);
    }

    public string Root => _temp.Path;

    public string State => Path.Combine(Root, "state");

    public string ParkDir => Path.Combine(Root, "park");

    public string Parked => Path.Combine(ParkDir, "parked");

    public string Pending => Path.Combine(Parked, "pending");

    public string JournalPath => Path.Combine(State, "journal", Session + ".jsonl");

    public string OutDirectory => Path.Combine(State, "out");

    // Skips the test when the temp root lies inside a git work tree of the machine.
    public void SkipInsideRepository() =>
        Assert.SkipWhen(GitWorkTree.Find(Root) is not null, "the temp directory lies inside a git work tree");

    // Makes the directory of the park a repository of its own with this configuration.
    public void MakeRepository(string? config)
    {
        string git = Path.Combine(ParkDir, ".git");
        _ = Directory.CreateDirectory(git);
        if (config is null)
        {
            return;
        }

        File.WriteAllText(Path.Combine(git, "config"), config);
    }

    // Makes an ordinary refusal of the directory of the park, of the kind named; gives the state directory the guard
    // must be checked against (a kind that is no repository or link problem puts the state directory inside it).
    public string Refuse(string kind)
    {
        if (kind is "remote" or "include")
        {
            MakeRepository(kind is "remote" ? "[remote \"o\"]\n\turl = x\n" : "[include]\n\tpath = x\n");
            return State;
        }

        if (kind is "worktree")
        {
            File.WriteAllText(Path.Combine(ParkDir, ".git"), "gitdir: /x\n");
            return State;
        }

        if (kind is "gitlink")
        {
            _ = Directory.CreateSymbolicLink(Path.Combine(ParkDir, ".git"), State);
            return State;
        }

        if (kind is "parkedlink" or "pendinglink" or "parkedfile" or "pendingfile")
        {
            RefuseParked(kind);
            return State;
        }

        string inside = Path.Combine(ParkDir, "state");
        _ = Directory.CreateDirectory(inside);
        return inside;
    }

    // A link or a file in the place of parked or of parked/pending.
    private void RefuseParked(string kind)
    {
        if (kind is "parkedlink")
        {
            _ = Directory.CreateSymbolicLink(Parked, State);
            return;
        }

        if (kind is "parkedfile")
        {
            File.WriteAllText(Parked, "x");
            return;
        }

        _ = Directory.CreateDirectory(Parked);
        if (kind is "pendinglink")
        {
            _ = Directory.CreateSymbolicLink(Pending, State);
            return;
        }

        File.WriteAllText(Pending, "x");
    }

    // Writes one line of the journal through the real writer of the host.
    public void Step(string command, string[] args, string? address, string answer, int code = 0, int mark = 0)
    {
        HostJournal journal = new(State, new FixedTimeProvider());
        Assert.True(journal.Write(Session, command, args, address, locator: null, answer, code, mark));
    }

    // Writes one line of the journal that resolved no address.
    public void Step(string command, string[] args, string answer, int code = 0) =>
        Step(command, args, address: null, answer, code);

    // The arguments of the command with the defaults of this world.
    public ParkArguments Arguments(
        string name = "SalesOrderSave",
        IParkLayer? layer = null,
        string? steps = null,
        string? state = null,
        int[]? trees = null,
        int[]? shots = null,
        string? parkDir = null,
        string? journal = null,
        string? journalPath = null)
    {
        return new()
        {
            Site = Site,
            ParkDir = parkDir ?? ParkDir,
            StateDirectory = state ?? State,
            JournalPath = journalPath ?? JournalPath,
            Journal = journal ?? Session,
            Name = name,
            Steps = steps,
            TreeAsserts = trees ?? [],
            ShotAsserts = shots ?? [],
            Layer = layer,
            Version = "1.2.3",
        };
    }

    // The seven steps of the example of the brief, as the real host would have written them. The shot is a picture
    // in the out directory of the state when it is made (see MakePicture).
    public void SevenSteps()
    {
        Step("open", ["SO301000"], "SO301000", "SO301000 loaded");
        Step("set", ["Order.Description", "lab check"], "Order.Description", "ok");
        Step("act", ["save"], "save", "ok");
        Step("net", ["*save*", "status"], address: null, "1 match: POST /api/save 200 1,234 B status=p\"Saved\"");
        Step("get", ["Details"], "Details", "p\"3 rows\"");
        Step("cache", [], address: null, "build=p\"2025.1\" page=p\"2025.1\" stale=no from_cache=yes transfer=0 delivery=0");
        Step("shot", ["Order.OrderNbr"], "Order.OrderNbr", PictureAnswer);
    }

    // The path of the picture of the shot of the seven steps, in the out directory of the state.
    public string PicturePath => Path.Combine(OutDirectory, Session, "shot-7.png");

    private string PictureAnswer => PicturePath + " 100x50 tokens=12";

    // Makes the picture of the shot, with these bytes.
    public void MakePicture(byte[] bytes)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(PicturePath)!);
        File.WriteAllBytes(PicturePath, bytes);
    }

    // The snapshot of the whole root.
    public string[] Snapshot() => TreeSnapshot.Take(Root);

    public void Dispose() => _temp.Dispose();
}
