using System.Globalization;
using System.Runtime.Versioning;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// scripts/install.sh against its header: the arguments, the refusals of the prerequisites before any
// restore, the pre-check of Sy11a.Analyzers, the two failures of the restore, the version, the links of a whole run
// and its re-run, a skill that is not ours, and a missing HOME. The checkout is a temporary git repository that holds a
// copy of the script and the few files it reads (Uicheck.slnx, global.json, Directory.Packages.props, nuget.config),
// tagged v0.1.0. A fake dotnet first on the PATH records its calls and builds nothing: its publish copies a fake
// uicheck that records its own calls. HOME, UICHECK_CONFIG_DIR and NUGET_PACKAGES point into the scratch folder, so
// nothing is built or downloaded and nothing of the user is read or written. The script, git and the fakes run as
// child processes: large (R-025).
[UnsupportedOSPlatform("windows")]
public sealed class InstallScriptTests : IDisposable
{
    private const string AnalyzersVersion = "1.2.3";
    private const string FeedUrl = "https://nuget.pkg.github.com/acme/index.json";

    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(1);
    private static readonly StringComparer _ordinal = StringComparer.Ordinal;

    // The packages scripts/parked-template.sh pins from Directory.Packages.props.
    private static readonly string[] _templatePins =
        ["Microsoft.Playwright", "Microsoft.Playwright.NUnit", "NUnit", "NUnit3TestAdapter", "Microsoft.NET.Test.Sdk"];

    private readonly string _scratch = Directory.CreateTempSubdirectory("uicheck-install-").FullName;
    private readonly string _checkout;
    private readonly string _home;
    private readonly string _prefix;
    private readonly string _binDir;
    private readonly string _nugetPackages;
    private readonly string _fakes;
    private readonly string _dotnetCalls;
    private readonly string _uicheckCalls;
    private readonly string _parkRestores;
    private readonly string _park;

    public InstallScriptTests()
    {
        _checkout = Directory.CreateDirectory(Path.Combine(_scratch, "checkout")).FullName;
        _home = Directory.CreateDirectory(Path.Combine(_scratch, "home")).FullName;
        _prefix = Path.Combine(_home, ".local", "share", "uicheck");
        _binDir = Path.Combine(_home, ".local", "bin");
        _nugetPackages = Directory.CreateDirectory(Path.Combine(_scratch, "nuget")).FullName;
        _fakes = Directory.CreateDirectory(Path.Combine(_scratch, "fakes")).FullName;
        _dotnetCalls = Path.Combine(_scratch, "dotnet-calls.txt");
        _uicheckCalls = Path.Combine(_scratch, "uicheck-calls.txt");
        _parkRestores = Path.Combine(_scratch, "park-restores.txt");
        _park = Path.Combine(_scratch, "park");
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (!Directory.Exists(_scratch))
        {
            return;
        }

        Directory.Delete(_scratch, recursive: true);
    }

    // --help prints the header of the script without its comment marks (lines 2 to the end of the comment) and
    // nothing else.
    [Fact]
    public async Task Install_Help_PrintsTheUsageHeaderAsync()
    {
        await CheckoutAsync();

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--help");

        Assert.Equal(0, code);
        string[] lines = Lines(output);
        Assert.Equal(
            "Installs uicheck from this source checkout (Linux, linux-x64). Non-interactive, no sudo, safe to re-run.",
            lines[0]);
        Assert.Contains(
            "  scripts/install.sh [--prefix <dir>] [--bin-dir <dir>] [--agent claude|opencode|both|none]", lines, _ordinal);
        Assert.Equal(await HeaderAsync(), output);
        Assert.False(File.Exists(_dotnetCalls));
    }

    [Fact]
    public async Task Install_UnknownOption_FailsAsync()
    {
        await CheckoutAsync();

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--bogus");

        Assert.Equal(1, code);
        Assert.Equal("== Arguments\n   FAIL  unknown argument: --bogus (see --help)\n", output);
        Assert.False(File.Exists(_dotnetCalls));
    }

    // A uicheck in the bin-dir that is not a link of this install (a regular file, a link outside the prefix) is
    // refused in the prerequisites: no restore, no Version step, and the file is left as it was.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Install_ForeignUicheckInBinDir_FailsBeforeTheRestoreAsync(bool link)
    {
        await CheckoutAsync();
        _ = Directory.CreateDirectory(_binDir);
        string uicheck = Path.Combine(_binDir, "uicheck");
        string expected;
        if (link)
        {
            string elsewhere = Path.Combine(_scratch, "elsewhere-uicheck");
            await File.WriteAllTextAsync(elsewhere, "foreign", Cancel);
            _ = File.CreateSymbolicLink(uicheck, elsewhere);
            expected = "   FAIL  " + uicheck + " is a link that does not point into " + _prefix + ": remove it yourself";
        }
        else
        {
            await File.WriteAllTextAsync(uicheck, "foreign", Cancel);
            expected = "   FAIL  " + uicheck + " exists and is not a link of this install: remove it yourself";
        }

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers");

        Assert.Equal(1, code);
        string[] lines = Lines(output);
        Assert.Equal("== Prerequisites", lines[0]);
        Assert.Equal(expected, lines[^1]);
        Assert.DoesNotContain("== Version", lines, _ordinal);
        await AssertNoBuildCallAsync();
        Assert.Equal("foreign", await File.ReadAllTextAsync(uicheck, Cancel));
    }

    // --park-dir relative, or an existing folder with files and no Parked.csproj: refused in the prerequisites, before
    // any restore.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Install_BadParkDir_FailsBeforeTheRestoreAsync(bool relative)
    {
        await CheckoutAsync();
        string park = Directory.CreateDirectory(Path.Combine(_scratch, "park")).FullName;
        await File.WriteAllTextAsync(Path.Combine(park, "notes.txt"), "x", Cancel);
        string argument = relative ? "park" : park;
        string expected = relative
            ? "   FAIL  --park-dir must be an absolute path"
            : "   FAIL  " + park + " is not empty and has no Parked.csproj";

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers", "--park-dir", argument);

        Assert.Equal(1, code);
        string[] lines = Lines(output);
        Assert.Equal("== Prerequisites", lines[0]);
        Assert.Equal(expected, lines[^1]);
        Assert.DoesNotContain("== Version", lines, _ordinal);
        await AssertNoBuildCallAsync();
        Assert.Equal(["notes.txt"], Entries(park), _ordinal);
    }

    // The pre-check looks into NUGET_PACKAGES only: the folder of the version there is ok, its absence a WARN, and the
    // run goes on either way.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Install_AnalyzersPreCheck_LooksIntoTheGlobalPackagesAsync(bool cached)
    {
        const string warn =
            "   WARN  Sy11a.Analyzers " + AnalyzersVersion + " not cached: the restore needs the private feed github";
        await CheckoutAsync();
        string folder = Path.Combine(_nugetPackages, "sy11a.analyzers", AnalyzersVersion);
        if (cached)
        {
            _ = Directory.CreateDirectory(folder);
        }

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers");

        Assert.True(code is 0, output);
        string[] lines = Lines(output);
        string ok = "   ok    Sy11a.Analyzers " + AnalyzersVersion + " in " + folder;
        Assert.Equal(cached, lines.Contains(ok, _ordinal));
        Assert.Equal(!cached, lines.Contains(warn, _ordinal));
    }

    // A restore that the private feed refuses (NU1301 and 401 for a Sy11a package): the FAIL of the feed with the two
    // ways out, the first one into the user's NuGet config; the repository's nuget.config is left byte for byte.
    [Fact]
    public async Task Install_RestoreRefusedByThePrivateFeed_FailsWithTheWaysOutAsync()
    {
        const string config = "--configfile \"$HOME/.nuget/NuGet/NuGet.Config\"";
        const string credentials = "--username <user> --password <token with read:packages> --store-password-in-clear-text";
        await CheckoutAsync(
            restoreFailure:
                "/x/src/Uicheck/Uicheck.csproj : error NU1301: Failed to retrieve information about 'Sy11a.Analyzers' from"
                + " remote source 'https://nuget.pkg.github.com/acme/download/sy11a.analyzers/index.json'.\n"
                + "  Response status code does not indicate success: 401 (Unauthorized).");
        string nugetConfig = Path.Combine(_checkout, "nuget.config");
        byte[] before = await File.ReadAllBytesAsync(nugetConfig, Cancel);

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers");

        Assert.Equal(1, code);
        string expected =
            "== Build\n"
            + "   FAIL  Sy11a.Analyzers " + AnalyzersVersion
            + " could not be restored from the private feed github (nuget.config)\n"
            + "         (a) authenticate the feed for this user (the user's NuGet config, not the repository's nuget.config):\n"
            + "             dotnet nuget add source " + FeedUrl + " --name github " + credentials + " " + config + "\n"
            + "               (if the source github already exists there: dotnet nuget update source github " + credentials
            + " " + config + ")\n"
            + "         (b) or put the package folder into the global packages folder, copied from a machine that has it:\n"
            + "             " + Path.Combine(_nugetPackages, "sy11a.analyzers", AnalyzersVersion) + "/\n"
            + "         log: " + Path.Combine(_prefix, "install.log") + "\n";
        Assert.EndsWith(expected, output, StringComparison.Ordinal);
        Assert.Equal(before, await File.ReadAllBytesAsync(nugetConfig, Cancel));
        Assert.False(Directory.Exists(Path.Combine(_home, ".nuget", "NuGet")));
    }

    // A restore that fails otherwise: the generic FAIL that names the log, and the tail of the log under it.
    [Fact]
    public async Task Install_RestoreFailingOtherwise_FailsWithTheLogTailAsync()
    {
        await CheckoutAsync(restoreFailure: "error MSB1009: Project file does not exist.");

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers");

        Assert.Equal(1, code);
        string[] lines = Lines(output);
        string fail = "   FAIL  dotnet restore --locked-mode (log: " + Path.Combine(_prefix, "install.log") + ")";
        int at = Array.IndexOf(lines, fail);
        Assert.True(at > 0, output);
        Assert.Equal("== Build", lines[at - 1]);
        Assert.Contains("         ---- dotnet restore --locked-mode", lines[(at + 1)..], _ordinal);
        Assert.Equal("         error MSB1009: Project file does not exist.", lines[^1]);
        Assert.DoesNotContain("could not be restored from the private feed", output, StringComparison.Ordinal);
        Assert.DoesNotContain("== Link", lines, _ordinal);
    }

    // HEAD on the tag with a clean tree: the version of the tag, no WARN; one commit after it: -dirty with the WARN.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Install_Version_IsTheTagOrDirtyAsync(bool commitAfter)
    {
        await CheckoutAsync();
        if (commitAfter)
        {
            await GitAsync("commit", "-q", "--allow-empty", "-m", "second");
        }

        string sha = await GitOutputAsync("rev-parse", "--short", "HEAD");

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers");

        Assert.True(code is 0, output);
        string[] lines = Lines(output);
        string version = commitAfter ? "0.1.0-dirty" : "0.1.0";
        Assert.Contains("   ok    version " + version, lines, _ordinal);
        Assert.Contains("   ok    commit " + sha, lines, _ordinal);
        Assert.Equal(commitAfter, lines.Contains("   WARN  HEAD is not v0.1.0: a -dirty build", _ordinal));
        Assert.DoesNotContain("   WARN  the working tree is dirty: a -dirty build", lines, _ordinal);
        Assert.Equal(Path.Combine(_prefix, version + "-" + sha), new FileInfo(Path.Combine(_prefix, "current")).LinkTarget);
    }

    [Fact]
    public async Task Install_NoTag_FailsAsync()
    {
        await CheckoutAsync(tag: false);

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers");

        Assert.Equal(1, code);
        string[] lines = Lines(output);
        Assert.Equal("== Version", lines[^2]);
        Assert.Equal("   FAIL  no tag vX.Y.Z reachable from HEAD", lines[^1]);
        await AssertNoBuildCallAsync();
    }

    // A whole run on the fakes, then the same run again: both exit 0, current links to the folder of the version, the
    // uicheck of the bin-dir links into the prefix, and the prefix and the bin-dir hold no leftover of either run.
    [Fact]
    public async Task Install_HappyPath_LinksIntoThePrefixAndIsIdempotentAsync()
    {
        await CheckoutAsync();
        string sha = await GitOutputAsync("rev-parse", "--short", "HEAD");
        string versionDir = Path.Combine(_prefix, "0.1.0-" + sha);
        string current = Path.Combine(_prefix, "current");
        string uicheck = Path.Combine(_binDir, "uicheck");

        for (int run = 1; run <= 2; run++)
        {
            (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers");

            Assert.True(code is 0, "run " + run.ToString(CultureInfo.InvariantCulture) + ":\n" + output);
            string[] lines = Lines(output);
            Assert.Contains("== Done", lines, _ordinal);
            Assert.Contains("   ok    " + current + " -> " + versionDir, lines, _ordinal);
            Assert.Contains("   ok    " + uicheck + " -> " + current + "/uicheck", lines, _ordinal);
            Assert.Contains("   ok    uicheck --version: uicheck 0.1.0+fake", lines, _ordinal);
            Assert.Contains("   ok    skipped (--skip-browsers)", lines, _ordinal);
            Assert.Contains("   ok    skipped (--agent none)", lines, _ordinal);
            Assert.Equal(versionDir, new FileInfo(current).LinkTarget);
            string? target = new FileInfo(uicheck).LinkTarget;
            Assert.NotNull(target);
            Assert.StartsWith(_prefix + "/", target, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(versionDir, "uicheck")));
            Assert.False(File.Exists(Path.Combine(versionDir, "uicheck.pdb")));
            Assert.Equal(["0.1.0-" + sha, "current", "install.log"], Entries(_prefix), _ordinal);
            Assert.Equal(["uicheck"], Entries(_binDir), _ordinal);
        }

        string[] calls = await File.ReadAllLinesAsync(_uicheckCalls, Cancel);
        Assert.DoesNotContain(calls, call => call.StartsWith("install-browsers", StringComparison.Ordinal));
    }

    // A skill install that answers "skill not ours" (exit 2): a WARN that leaves the decision to the operator, the run
    // ends with exit 0, and the script never passed --force itself.
    [Fact]
    public async Task Install_SkillNotOurs_WarnsAndNeverForcesAsync()
    {
        await CheckoutAsync(skillNotOurs: true);
        string skill = Path.Combine(_home, ".claude", "skills", "uicheck");

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "claude", "--skip-browsers");

        Assert.True(code is 0, output);
        string[] lines = Lines(output);
        int at = Array.IndexOf(lines, "   WARN  skill not ours: " + skill + " (use --force)");
        Assert.True(at > 0, output);
        Assert.Equal("== Skill", lines[at - 1]);
        Assert.Equal("         the operator decides: uicheck skill install --claude --force", lines[at + 1]);
        Assert.Contains("== Done", lines, _ordinal);
        string[] calls = await File.ReadAllLinesAsync(_uicheckCalls, Cancel);
        Assert.Contains("skill install --claude", calls, _ordinal);
        Assert.DoesNotContain(calls, call => call.Contains("--force", StringComparison.Ordinal));
    }

    // No usable HOME (unset, empty, relative) and no --prefix and --bin-dir: refused before anything else.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/home")]
    public async Task Install_NoHome_FailsAsync(string? home)
    {
        await CheckoutAsync();

        (int code, string output) = await InstallAsync(
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["HOME"] = home },
            "--agent",
            "none",
            "--skip-browsers");

        Assert.Equal(1, code);
        Assert.Equal("== Prerequisites\n   FAIL  HOME is unset, empty or relative: pass --prefix and --bin-dir\n", output);
        Assert.False(File.Exists(_dotnetCalls));
    }

    // --park-dir: after the package, one restore of Parked.csproj with the config of the park and a
    // fresh empty global packages folder under the prefix writes packages.lock.json; obj/ and the packages folder are
    // gone after it, and the run guard of uicheck no longer misses the lock.
    [Fact]
    public async Task Install_ParkDir_RestoresOnceAndKeepsTheLockAsync()
    {
        await CheckoutAsync(park: true);

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers", "--park-dir", _park);

        Assert.True(code is 0, output);
        string[] lines = Lines(output);
        int at = Array.IndexOf(lines, "   ok    packages/Uicheck.Testing.0.1.0.nupkg");
        Assert.True(at > 0, output);
        Assert.Equal("   ok    packages.lock.json", lines[at + 1]);
        string text = await File.ReadAllTextAsync(Path.Combine(_park, "packages.lock.json"), Cancel);
        Assert.Contains("\"resolved\": \"0.1.0\"", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_park, "obj")));
        Assert.DoesNotContain(Entries(_prefix), name => name.StartsWith(".park-packages-", StringComparison.Ordinal));
        ParkRestore restore = Assert.Single(await ParkRestoresAsync());
        string project = Path.Combine(_park, "Parked.csproj");
        Assert.Equal("restore " + project + " --configfile " + Path.Combine(_park, "nuget.config"), restore.Arguments);
        Assert.StartsWith(Path.Combine(_prefix, ".park-packages-"), restore.NugetPackages, StringComparison.Ordinal);
        Assert.NotEqual(_nugetPackages, restore.NugetPackages, _ordinal);
        Assert.True(restore.PackagesEmpty);
        Assert.False(restore.LockBefore);

        // The template is the real one with a fake lock and package: assert only that the lock is no longer missing.
        Answer? answer = ParkProjectGuard.Check(_park);
        Assert.NotEqual("test project refused: missing packages.lock.json", answer?.Line, _ordinal);
    }

    // A rerun over the park dir of a first run whose lock and obj/ are stale: both go before the restore, which
    // writes the lock again.
    [Fact]
    public async Task Install_ParkDirRerun_ReplacesTheOldLockAsync()
    {
        await CheckoutAsync(park: true);
        (int first, string firstOutput) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers", "--park-dir", _park);
        Assert.True(first is 0, firstOutput);
        string lockFile = Path.Combine(_park, "packages.lock.json");
        await File.WriteAllTextAsync(lockFile, "{ \"old\": true }\n", Cancel);
        _ = Directory.CreateDirectory(Path.Combine(_park, "obj"));

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers", "--park-dir", _park);

        Assert.True(code is 0, output);
        Assert.Contains("   ok    packages.lock.json", Lines(output), _ordinal);
        string text = await File.ReadAllTextAsync(lockFile, Cancel);
        Assert.DoesNotContain("\"old\"", text, StringComparison.Ordinal);
        Assert.Contains("\"resolved\": \"0.1.0\"", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_park, "obj")));
        ParkRestore[] restores = await ParkRestoresAsync();
        Assert.Equal(2, restores.Length);
        Assert.False(restores[1].LockBefore);
        Assert.True(restores[1].PackagesEmpty);
    }

    // A restore that writes no lock, or a lock of another version of Uicheck.Testing: the FAIL that names the log,
    // and the packages folder of the restore is gone all the same.
    [Theory]
    [InlineData("none")]
    [InlineData("0.0.9")]
    public async Task Install_ParkDirRestoreWithoutTheLock_FailsAsync(string fakeLock)
    {
        await CheckoutAsync(park: true);

        (int code, string output) = await InstallAsync(
            new Dictionary<string, string?>(StringComparer.Ordinal) { ["FAKE_DOTNET_PARK_LOCK"] = fakeLock },
            "--agent",
            "none",
            "--skip-browsers",
            "--park-dir",
            _park);

        Assert.Equal(1, code);
        Assert.Equal(
            "   FAIL  the restore of " + _park + " wrote no packages.lock.json for Uicheck.Testing 0.1.0 (log: "
                + Path.Combine(_prefix, "install.log") + ")",
            Lines(output)[^1]);
        _ = Assert.Single(await ParkRestoresAsync());
        Assert.DoesNotContain(Entries(_prefix), name => name.StartsWith(".park-packages-", StringComparison.Ordinal));
    }

    // The parked tests of a park dir, at the top and in pending/, are left byte for byte by a rerun of the step.
    [Fact]
    public async Task Install_ParkDirRerun_LeavesTheParkedTestsAsync()
    {
        await CheckoutAsync(park: true);
        (int first, string firstOutput) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers", "--park-dir", _park);
        Assert.True(first is 0, firstOutput);
        string accepted = Path.Combine(_park, "parked", "Accepted.cs");
        string pending = Path.Combine(_park, "parked", "pending", "Pending.cs");
        byte[] acceptedBytes = "// accepted\nclass Accepted { }\n"u8.ToArray();
        byte[] pendingBytes = "// pending\nclass Pending { }\n"u8.ToArray();
        await File.WriteAllBytesAsync(accepted, acceptedBytes, Cancel);
        await File.WriteAllBytesAsync(pending, pendingBytes, Cancel);

        (int code, string output) = await InstallAsync([with(StringComparer.Ordinal)], "--agent", "none", "--skip-browsers", "--park-dir", _park);

        Assert.True(code is 0, output);
        Assert.Equal(acceptedBytes, await File.ReadAllBytesAsync(accepted, Cancel));
        Assert.Equal(pendingBytes, await File.ReadAllBytesAsync(pending, Cancel));
    }

    private static string[] Lines(string output) => output.TrimEnd('\n').Split('\n');

    // The restores of a Parked.csproj the fake dotnet recorded, four lines each; none when it recorded none.
    private async Task<ParkRestore[]> ParkRestoresAsync()
    {
        string[] lines = File.Exists(_parkRestores) ? await File.ReadAllLinesAsync(_parkRestores, Cancel) : [];
        Assert.Equal(0, lines.Length % 4);
        IEnumerable<ParkRestore> restores = lines.Chunk(4).Select(record => new ParkRestore(
            Value(record[0], "args="),
            Value(record[1], "NUGET_PACKAGES="),
            Value(record[2], "empty=") is "yes",
            Value(record[3], "lock=") is "yes"));
        return [.. restores];

        static string Value(string line, string key)
        {
            Assert.StartsWith(key, line, StringComparison.Ordinal);
            return line[key.Length..];
        }
    }

    // The names in a folder, in ordinal order.
    private static string[] Entries(string folder) =>
        [.. Directory.EnumerateFileSystemEntries(folder).Select(path => Path.GetFileName(path)).Order(_ordinal)];

    // The fake dotnet was asked for nothing but its version.
    private async Task AssertNoBuildCallAsync()
    {
        string[] calls = File.Exists(_dotnetCalls) ? await File.ReadAllLinesAsync(_dotnetCalls, Cancel) : [];
        Assert.All(calls, call => Assert.Equal("--version", call));
    }

    // The usage text as the script's sed prints it: the comment lines from line 2 to the first line that is neither a
    // comment nor empty, without "# " or "#".
    private async Task<string> HeaderAsync()
    {
        string[] lines = await File.ReadAllLinesAsync(Path.Combine(_checkout, "scripts", "install.sh"), Cancel);
        List<string> header = [];
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (i > 1 && line.Length > 0 && line[0] != '#')
            {
                break;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                header.Add(line[2..]);
            }
            else if (line.StartsWith('#'))
            {
                header.Add(line[1..]);
            }
        }

        return string.Join('\n', header) + "\n";
    }

    // The checkout: the script and the files it reads, one commit on master tagged v0.1.0 (unless tag is false), and
    // the fakes. restoreFailure is what the fake restore prints before it exits 1; skillNotOurs makes the fake skill
    // install answer as for a skill folder it did not write; park adds what step 7 (--park-dir) reads.
    private async Task CheckoutAsync(
        string? restoreFailure = null, bool tag = true, bool skillNotOurs = false, bool park = false)
    {
        // The installer is for Linux (linux-x64): its fakes are Unix executables (file modes), its prefix a Unix one.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "install.sh installs for Linux (Unix file modes, linux-x64)");
        ChildRun.SkipUnlessShell("bash");
        string scripts = Directory.CreateDirectory(Path.Combine(_checkout, "scripts")).FullName;
        File.Copy(Path.Combine(ParkedTemplate.FindRepositoryRoot(), "scripts", "install.sh"), Path.Combine(scripts, "install.sh"));
        await File.WriteAllTextAsync(Path.Combine(_checkout, "Uicheck.slnx"), "<Solution />\n", Cancel);
        await File.WriteAllTextAsync(
            Path.Combine(_checkout, "global.json"),
            "{\n  \"sdk\": {\n    \"version\": \"10.0.100\",\n    \"rollForward\": \"latestPatch\"\n  }\n}\n",
            Cancel);
        await File.WriteAllTextAsync(
            Path.Combine(_checkout, "Directory.Packages.props"),
            "<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"Sy11a.Analyzers\" Version=\"[" + AnalyzersVersion
                + "]\" />\n  </ItemGroup>\n</Project>\n",
            Cancel);
        await File.WriteAllTextAsync(
            Path.Combine(_checkout, "nuget.config"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <packageSources>\n    <clear />\n"
                + "    <add key=\"nuget.org\" value=\"https://api.nuget.org/v3/index.json\" protocolVersion=\"3\" />\n"
                + "    <add key=\"github\" value=\"" + FeedUrl + "\" protocolVersion=\"3\" />\n"
                + "  </packageSources>\n</configuration>\n",
            Cancel);
        if (park)
        {
            await File.WriteAllTextAsync(Path.Combine(_checkout, "Directory.Packages.props"), ParkTemplateSources(), Cancel);
        }

        await GitAsync("init", "-q", "-b", "master");
        await GitAsync("add", "-A");
        await GitAsync("commit", "-q", "-m", "first");
        if (tag)
        {
            await GitAsync("tag", "v0.1.0");
        }

        await WriteFakesAsync(restoreFailure, skillNotOurs);
    }

    // What step 7 reads beyond the files above: scripts/parked-template.sh and the template project it reads, copied
    // into the checkout; the answer is the Directory.Packages.props of the checkout with the exact pins it needs (those
    // of the repository) added.
    private string ParkTemplateSources()
    {
        string root = ParkedTemplate.FindRepositoryRoot();
        File.Copy(
            Path.Combine(root, "scripts", "parked-template.sh"), Path.Combine(_checkout, "scripts", "parked-template.sh"));
        string template = Directory.CreateDirectory(Path.Combine(_checkout, "tests", "Uicheck.Parked.Template")).FullName;
        File.Copy(
            Path.Combine(root, "tests", "Uicheck.Parked.Template", "Uicheck.Parked.Template.csproj"),
            Path.Combine(template, "Uicheck.Parked.Template.csproj"));
        string pins = string.Concat(
            _templatePins.Select(id => "    <PackageVersion Include=\"" + id + "\" Version=\"" + ParkedTemplate.Pin(root, id) + "\" />\n"));
        return "<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"Sy11a.Analyzers\" Version=\"[" + AnalyzersVersion
            + "]\" />\n" + pins + "  </ItemGroup>\n</Project>\n";
    }

    // A dotnet that records each call in a line and builds nothing: --version prints an SDK, restore fails with the
    // given text or does nothing, publish copies the fake uicheck (and a .pdb the script deletes) into its -o folder,
    // pack writes the Uicheck.Testing.<PackageVersion>.nupkg into its -o folder. A restore of a Parked.csproj records
    // its arguments, its NUGET_PACKAGES, whether that folder was there and empty and whether the lock was there, then
    // fills obj/ and the packages folder and writes packages.lock.json beside the project with Uicheck.Testing
    // resolved to the pin of Directory.Packages.props; FAKE_DOTNET_PARK_LOCK=none writes no lock, another value a
    // lock of that version. The fake uicheck records its calls, prints a version, and answers skill install with an
    // install or with "skill not ours" (exit 2).
    private async Task WriteFakesAsync(string? restoreFailure, bool skillNotOurs)
    {
        string restore = restoreFailure is null
            ? "  restore) if [ -n \"$proj\" ]; then\n"
                + "      park=\"${proj%/*}\"\n"
                + "      { printf 'args=%s\\n' \"$*\"; printf 'NUGET_PACKAGES=%s\\n' \"${NUGET_PACKAGES:-}\"\n"
                + "        if [ -d \"${NUGET_PACKAGES:-}\" ] && [ -z \"$(ls -A -- \"$NUGET_PACKAGES\")\" ];"
                + " then echo empty=yes; else echo empty=no; fi\n"
                + "        if [ -e \"$park/packages.lock.json\" ]; then echo lock=yes; else echo lock=no; fi\n"
                + "      } >> '" + _parkRestores + "'\n"
                + "      v=\"$(sed -n 's|.*Include=\"Uicheck.Testing\" Version=\"\\[\\(.*\\)\\]\".*|\\1|p'"
                + " \"$park/Directory.Packages.props\")\"\n"
                + "      mkdir -p \"$park/obj\" \"$NUGET_PACKAGES/uicheck.testing/$v\" && printf x > \"$park/obj/project.assets.json\"\n"
                + "      case \"${FAKE_DOTNET_PARK_LOCK:-}\" in none) v='' ;; ?*) v=\"$FAKE_DOTNET_PARK_LOCK\" ;; esac\n"
                + "      if [ -n \"$v\" ]; then\n"
                + "        printf '{\\n  \"version\": 2,\\n  \"dependencies\": {\\n    \"net10.0\": {\\n"
                + "      \"Uicheck.Testing\": {\\n        \"type\": \"Direct\",\\n        \"requested\": \"[%s]\",\\n"
                + "        \"resolved\": \"%s\",\\n        \"contentHash\": \"fake\"\\n      }\\n    }\\n  }\\n}\\n'"
                + " \"$v\" \"$v\" > \"$park/packages.lock.json\"\n"
                + "      fi\n"
                + "    fi ;;\n"
            : "  restore) cat <<'OUT'\n" + restoreFailure + "\nOUT\n    exit 1 ;;\n";
        await WriteExecutableAsync(
            Path.Combine(_fakes, "dotnet"),
            "#!/bin/sh\n"
                + "printf '%s\\n' \"$*\" >> '" + _dotnetCalls + "'\n"
                + "out=''; prev=''; proj=''; pv=''\n"
                + "for a in \"$@\"; do\n"
                + "  if [ \"$prev\" = -o ]; then out=\"$a\"; fi\n"
                + "  case \"$a\" in\n"
                + "    -p:PackageVersion=*) pv=\"${a#-p:PackageVersion=}\" ;;\n"
                + "    */Parked.csproj) proj=\"$a\" ;;\n"
                + "  esac\n"
                + "  prev=\"$a\"\n"
                + "done\n"
                + "case \"$1\" in\n"
                + "  --version) echo 10.0.100 ;;\n"
                + restore
                + "  publish) mkdir -p \"$out\" && cp '" + Path.Combine(_fakes, "uicheck") + "' \"$out/uicheck\""
                + " && chmod 755 \"$out/uicheck\" && printf x > \"$out/uicheck.pdb\" ;;\n"
                + "  pack) mkdir -p \"$out\" && printf nupkg > \"$out/Uicheck.Testing.$pv.nupkg\" ;;\n"
                + "esac\n");
        string skill = skillNotOurs
            ? "  skill) echo \"skill not ours: $HOME/.claude/skills/uicheck (use --force)\"; exit 2 ;;\n"
            : "  skill) echo \"installed the skill $3\" ;;\n";
        await WriteExecutableAsync(
            Path.Combine(_fakes, "uicheck"),
            "#!/bin/sh\n"
                + "printf '%s\\n' \"$*\" >> '" + _uicheckCalls + "'\n"
                + "case \"$1\" in\n"
                + "  --version) echo 'uicheck 0.1.0+fake' ;;\n"
                + skill
                + "esac\n");
    }

    private static async Task WriteExecutableAsync(string path, string text)
    {
        await File.WriteAllTextAsync(path, text, Cancel);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private async Task GitAsync(params string[] arguments) => _ = await GitOutputAsync(arguments);

    // The output of a git command that exits 0, without its last line end.
    private async Task<string> GitOutputAsync(params string[] arguments)
    {
        ChildRun.Result result = await ChildRun.RunAsync("git", arguments, _checkout, GitEnvironment(), _limit);
        Assert.True(result.Code is 0, "git " + string.Join(' ', arguments) + ": " + result.Output);
        return result.Output.TrimEnd('\n');
    }

    // The script with the git environment, the fakes first on the PATH, HOME, the config dir and the global packages
    // in the scratch folder, no XDG folders of the user, and the given variables on top of it.
    private async Task<(int Code, string Output)> InstallAsync(
        Dictionary<string, string?> extra, params string[] arguments)
    {
        Dictionary<string, string?> environment = GitEnvironment();
        environment["PATH"] = _fakes + ":" + Environment.GetEnvironmentVariable("PATH");
        environment["HOME"] = _home;
        environment["XDG_DATA_HOME"] = null;
        environment["XDG_CONFIG_HOME"] = null;
        environment["UICHECK_CONFIG_DIR"] = Path.Combine(_scratch, "config");
        environment["NUGET_PACKAGES"] = _nugetPackages;
        foreach ((string name, string? value) in extra)
        {
            environment[name] = value;
        }

        ChildRun.Result result = await ChildRun.RunAsync(
            "bash", [Path.Combine(_checkout, "scripts", "install.sh"), .. arguments], _checkout, environment, _limit);
        return (result.Code, result.Output);
    }

    // git with no configuration of the machine or the user, and a fixed author.
    private static Dictionary<string, string?> GitEnvironment()
    {
        return new(StringComparer.Ordinal)
        {
            ["GIT_CONFIG_GLOBAL"] = "/dev/null",
            ["GIT_CONFIG_NOSYSTEM"] = "1",
            ["GIT_AUTHOR_NAME"] = "test",
            ["GIT_AUTHOR_EMAIL"] = "test@example.invalid",
            ["GIT_COMMITTER_NAME"] = "test",
            ["GIT_COMMITTER_EMAIL"] = "test@example.invalid",
            ["GIT_DIR"] = null,
            ["GIT_WORK_TREE"] = null,
        };
    }

    // One restore of a Parked.csproj as the fake dotnet recorded it.
    private sealed record ParkRestore(string Arguments, string NugetPackages, bool PackagesEmpty, bool LockBefore);
}
