using System.Runtime.Versioning;
using Xunit;

namespace Uicheck.Host.Tests;

// The checks of scripts/release.sh before any build: a HEAD off master, a HEAD that origin/master does not hold, and a
// symlink on the way to the folders it empties. The checkout is a temporary git repository that holds a copy of the
// script alone (the script finds its root from its own path), so nothing is ever built: each case stops at a refusal
// before the first `dotnet`, except the cases of the origin line, which run to the end on a fake dotnet and fake
// scripts. origin/master is a ref set by hand (the script never fetches). The script and git run as child processes:
// large (R-025).
public sealed class ReleaseScriptTests : IDisposable
{
    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(1);

    private readonly string _scratch = Directory.CreateTempSubdirectory("uicheck-release-").FullName;
    private readonly string _checkout;

    public ReleaseScriptTests() => _checkout = Directory.CreateDirectory(Path.Combine(_scratch, "checkout")).FullName;

    public void Dispose()
    {
        if (!Directory.Exists(_scratch))
        {
            return;
        }

        // git writes its objects read-only; Windows does not delete a read-only file.
        string git = Path.Combine(_checkout, ".git");
        if (OperatingSystem.IsWindows() && Directory.Exists(git))
        {
            foreach (string file in Directory.EnumerateFiles(git, "*", SearchOption.AllDirectories))
            {
                FileAttributes attributes = File.GetAttributes(file);
                if (attributes.HasFlag(FileAttributes.ReadOnly))
                {
                    File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
            }
        }

        Directory.Delete(_scratch, recursive: true);
    }

    [Fact]
    public async Task Release_HeadOffMaster_IsRefusedAsync()
    {
        await CheckoutAsync();
        await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
        await GitAsync("checkout", "-q", "-b", "work");

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3");

        Assert.Equal(1, code);
        Assert.Equal("release: HEAD is not on the branch master (--allow-dirty for a test run)\n", output);
        Assert.False(Directory.Exists(Path.Combine(_checkout, "artifacts")));
    }

    // A detached HEAD is on no branch, even at the commit of master.
    [Fact]
    public async Task Release_DetachedHead_IsRefusedAsync()
    {
        await CheckoutAsync();
        await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
        await GitAsync("checkout", "-q", "--detach", "HEAD");

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3");

        Assert.Equal(1, code);
        Assert.Equal("release: HEAD is not on the branch master (--allow-dirty for a test run)\n", output);
    }

    // Not pushed: origin/master is one commit behind HEAD, or there is no origin/master at all.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Release_HeadThatOriginMasterDoesNotHold_IsRefusedAsync(bool behind)
    {
        await CheckoutAsync();
        if (behind)
        {
            await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
            await GitAsync("commit", "-q", "--allow-empty", "-m", "second");
        }

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3");

        Assert.Equal(1, code);
        Assert.Equal("release: origin/master does not hold HEAD: push and fetch first (--allow-dirty for a test run)\n", output);
        Assert.False(Directory.Exists(Path.Combine(_checkout, "artifacts")));
    }

    // A published commit, but a symlink on the way to the folders the script empties: refused before any rm, and the
    // folder the link points at keeps its files.
    [Theory]
    [InlineData("artifacts", "release: artifacts is a symlink\n")]
    [InlineData("artifacts/release", "release: artifacts/release is a symlink\n")]
    [InlineData("artifacts/release/stage", "release: artifacts/release/stage is a symlink\n")]
    public async Task Release_SymlinkedFolder_IsRefusedAndItsTargetKeptAsync(string link, string expected)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux");
        await CheckoutAsync();
        await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
        string outside = LinkedFolder(link);

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3");

        Assert.Equal(1, code);
        Assert.Equal(expected, output);
        Assert.NotNull(new DirectoryInfo(Path.Combine(_checkout, link)).LinkTarget);
        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(outside, "keep.txt"), TestContext.Current.CancellationToken));
        Assert.Equal(
            "keep",
            await File.ReadAllTextAsync(Path.Combine(outside, "stage", "keep.txt"), TestContext.Current.CancellationToken));
    }

    // --allow-dirty: a dirty tree, a HEAD off master and a HEAD that origin/master does not hold each print their
    // warning, in that order, and the run goes on (here to the refusal of a linked artifacts/, before any build).
    [Fact]
    public async Task Release_AllowDirty_WarnsForEachAndGoesOnAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux");
        await CheckoutAsync();
        await GitAsync("checkout", "-q", "-b", "work");
        _ = Directory.CreateDirectory(Path.Combine(_checkout, "src"));
        await File.WriteAllTextAsync(Path.Combine(_checkout, "src", "dirty.txt"), "x", TestContext.Current.CancellationToken);
        string outside = LinkedFolder("artifacts");

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3", "--allow-dirty");

        Assert.Equal(1, code);
        Assert.Equal(
            "release: WARNING the working tree is dirty: this is a test build, not a release\n"
                + "release: WARNING HEAD is not on the branch master: this is a test build, not a release\n"
                + "release: WARNING origin/master does not hold HEAD: this is a test build, not a release\n"
                + "release: artifacts is a symlink\n",
            output);
        Assert.Equal("keep", await File.ReadAllTextAsync(Path.Combine(outside, "keep.txt"), TestContext.Current.CancellationToken));
    }

    // A published commit on master with a clean tree prints no warning: the first line is the one of the linked
    // folder.
    [Fact]
    public async Task Release_PublishedCleanMaster_HasNoWarningAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux");
        await CheckoutAsync();
        await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
        _ = LinkedFolder("artifacts");

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3", "--allow-dirty");

        Assert.Equal(1, code);
        Assert.Equal("release: artifacts is a symlink\n", output);
    }

    // The dirty check covers what the build reads: an untracked file under src/ or tests/, and an ignored one that is
    // no build output (an ignored *.user is imported by MSBuild), refuse a published master.
    [Theory]
    [InlineData("src/App/New.cs")]
    [InlineData("tests/T/New.cs")]
    [InlineData("src/App/App.csproj.user")]
    [InlineData("Directory.Build.props")]
    public async Task Release_AnUntrackedOrIgnoredFileTheBuildReads_IsDirtyAsync(string file)
    {
        await CheckoutAsync();
        await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
        WriteFile(file);

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3");

        Assert.Equal(1, code);
        Assert.Equal("release: the working tree is dirty: commit or stash first (--allow-dirty for a test run)\n", output);
        Assert.False(Directory.Exists(Path.Combine(_checkout, "artifacts")));
    }

    // Ignored bin/ and obj/ under src/ and tests/ (the outputs of any build) and a file outside the paths the build
    // reads leave the tree clean: a published master goes on, with no warning, to the refusal of a linked artifacts/.
    [Fact]
    public async Task Release_BuildOutputsAndFilesOutsideTheBuild_AreNotDirtyAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux");
        await CheckoutAsync();
        await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
        WriteFile("src/App/bin/Release/net10.0/App.dll");
        WriteFile("src/App/obj/project.assets.json");
        WriteFile("tests/T/bin/Debug/T.dll");
        WriteFile("tests/T/obj/Debug/T.AssemblyInfo.cs");
        WriteFile("notes.txt");
        _ = LinkedFolder("artifacts");

        (int code, string output) = await ReleaseAsync([with(StringComparer.Ordinal)], "1.2.3");

        Assert.Equal(1, code);
        Assert.Equal("release: artifacts is a symlink\n", output);
    }

    // The origin line names the repository of origin/master, never a user part of its URL (a token): the whole run on
    // a fake dotnet, a fake scripts/parked-template.sh and a fake scripts/verify-release.sh, so nothing is built.
    [Theory]
    [InlineData("https://someone:tok3n-SECRET@example.invalid/acme/uicheck.git", "https://example.invalid/acme/uicheck.git")]
    [InlineData("https://tok3n-SECRET@example.invalid/acme/uicheck.git", "https://example.invalid/acme/uicheck.git")]
    [InlineData("ssh://someone@example.invalid/acme/uicheck.git", "ssh://example.invalid/acme/uicheck.git")]
    [InlineData("https://example.invalid/acme/uicheck.git", "https://example.invalid/acme/uicheck.git")]
    [InlineData(null, "none")]
    [UnsupportedOSPlatform("windows")]
    public async Task Release_PrintsTheOriginWithoutAUserPartAsync(string? remote, string printed)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux");
        await CheckoutAsync(fakeBuild: true);
        if (remote is not null)
        {
            await GitAsync("remote", "add", "origin", remote);
        }

        await GitAsync("update-ref", "refs/remotes/origin/master", "HEAD");
        string commit = await GitOutputAsync("rev-parse", "HEAD");

        (int code, string output) = await ReleaseAsync(
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["PATH"] = FakeDotnet() + ":" + Environment.GetEnvironmentVariable("PATH"),
            },
            "1.2.3");

        Assert.True(code is 0, output);
        string[] lines = output.Split('\n');
        Assert.Equal("release: commit " + commit, lines[2]);
        Assert.Equal("release: origin " + printed + " (as of the last fetch)", lines[3]);
        Assert.Equal("verify-release: fake artifacts/release/uicheck-1.2.3.sha256", lines[^2]);
        Assert.DoesNotContain("SECRET", output, StringComparison.Ordinal);
        Assert.DoesNotContain("someone", output, StringComparison.Ordinal);
    }

    // A file of the checkout with the folders on the way.
    private void WriteFile(string file)
    {
        string path = Path.Combine(_checkout, file);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
    }

    // A dotnet outside the checkout that builds nothing: publish writes a uicheck.dll and the Windows node of the
    // driver into its -o folder, pack writes the package of -p:PackageVersion into its -o folder. Returns its folder.
    [UnsupportedOSPlatform("windows")]
    private string FakeDotnet()
    {
        string bin = Directory.CreateDirectory(Path.Combine(_scratch, "bin")).FullName;
        string dotnet = Path.Combine(bin, "dotnet");
        File.WriteAllText(
            dotnet,
            "#!/bin/sh\n"
            + "out=''; prev=''; version=''\n"
            + "for a in \"$@\"; do\n"
            + "  if [ \"$prev\" = -o ]; then out=\"$a\"; fi\n"
            + "  case \"$a\" in -p:PackageVersion=*) version=\"${a#-p:PackageVersion=}\" ;; esac\n"
            + "  prev=\"$a\"\n"
            + "done\n"
            + "case \"$1\" in\n"
            + "  publish) mkdir -p \"$out/.playwright/node/win32_x64\" && printf x > \"$out/uicheck.dll\""
            + " && printf x > \"$out/.playwright/node/win32_x64/node.exe\" ;;\n"
            + "  pack) printf x > \"$out/Uicheck.Testing.$version.nupkg\" ;;\n"
            + "esac\n");
        File.SetUnixFileMode(dotnet, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return bin;
    }

    // A folder outside the checkout with a file (and a stage/ with a file), and a link to it at the given path of the
    // checkout (the folders on the way are made). Returns the outside folder.
    private string LinkedFolder(string link)
    {
        string outside = Directory.CreateDirectory(Path.Combine(_scratch, "outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
        _ = Directory.CreateDirectory(Path.Combine(outside, "stage"));
        File.WriteAllText(Path.Combine(outside, "stage", "keep.txt"), "keep");
        string at = Path.Combine(_checkout, link);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        _ = Directory.CreateSymbolicLink(at, outside);
        return outside;
    }

    // The checkout: the script, a .gitignore of /artifacts, bin/, obj/ and *.user (as in the repository), one commit
    // on master. With fakeBuild, scripts/ also holds a parked-template.sh that writes one file and a verify-release.sh
    // that prints its argument.
    private async Task CheckoutAsync(bool fakeBuild = false)
    {
        // Every test of the class makes its checkout first and then runs the script in bash: none runs without it.
        ChildRun.SkipUnlessShell("bash");
        string scripts = Directory.CreateDirectory(Path.Combine(_checkout, "scripts")).FullName;
        File.Copy(Path.Combine(ParkedTemplate.FindRepositoryRoot(), "scripts", "release.sh"), Path.Combine(scripts, "release.sh"));
        if (fakeBuild)
        {
            await File.WriteAllTextAsync(
                Path.Combine(scripts, "parked-template.sh"),
                "mkdir -p \"$2\" && printf x > \"$2/Parked.csproj\"\n",
                TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(
                Path.Combine(scripts, "verify-release.sh"),
                "printf 'verify-release: fake %s\\n' \"$1\"\n",
                TestContext.Current.CancellationToken);
        }

        await File.WriteAllTextAsync(
            Path.Combine(_checkout, ".gitignore"), "/artifacts\nbin/\nobj/\n*.user\n", TestContext.Current.CancellationToken);
        await GitAsync("init", "-q", "-b", "master");
        await GitAsync("add", "-A");
        await GitAsync("commit", "-q", "-m", "first");
    }

    private async Task GitAsync(params string[] arguments) => _ = await GitOutputAsync(arguments);

    // The output of a git command that exits 0, without its last line end.
    private async Task<string> GitOutputAsync(params string[] arguments)
    {
        ChildRun.Result result = await ChildRun.RunAsync("git", arguments, _checkout, GitEnvironment(), _limit);
        Assert.True(result.Code is 0, "git " + string.Join(' ', arguments) + ": " + result.Output);
        return result.Output.TrimEnd('\n');
    }

    // The script with the git environment and the given variables on top of it.
    private async Task<(int Code, string Output)> ReleaseAsync(
        Dictionary<string, string?> extra, params string[] arguments)
    {
        // release.sh needs the GNU tools of Linux (zip, sha256sum, find -printf) and the git state of a Linux checkout.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux");
        Dictionary<string, string?> environment = GitEnvironment();
        foreach ((string name, string? value) in extra)
        {
            environment[name] = value;
        }

        ChildRun.Result result = await ChildRun.RunAsync(
            "bash", [Path.Combine(_checkout, "scripts", "release.sh"), .. arguments], _checkout, environment, _limit);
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
}
