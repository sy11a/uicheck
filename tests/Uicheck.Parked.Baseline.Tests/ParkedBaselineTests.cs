using Uicheck.Core.Shots;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Parked.Baseline.Tests;

// The tree and shot helpers of a parked test: the baseline beside the test, the received file the run
// writes beside it, and the lines that name the files of the baseline and never the directory or the text
// of the page (decision 0002 B11). A temp directory stands in for the parked directory: the tests pass the
// source file of the test explicitly.
[Collection(ParkedSerial.Name)]
public sealed class ParkedBaselineTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>, IAsyncLifetime
{
    private const string TreeVerified = "LabParked.step1.tree.verified.yml";
    private const string TreeReceived = "LabParked.step1.tree.received.yml";
    private const string ShotVerified = "LabParked.step1.verified.png";
    private const string ShotReceived = "LabParked.step1.received.png";
    private const string Region = "css:#hdr";

    // Starts a run of the lab of the class (a delegate: the lab itself is the fixture's to dispose).
    private readonly Func<Task<ParkedRun>> _start = Starter(fixture.World);
    private readonly string _statePath = fixture.World.Lab.StatePath;
    private readonly string _configDirectory = fixture.World.ConfigDirectory;
    private readonly string _dir = Directory.CreateTempSubdirectory("uct-base-").FullName;

    // The targets of the links, outside the baseline directory: a folder of their own, not the top of the temp
    // directory, which the tests of another process (Uicheck.Parked.Site.Tests) list at the same time.
    private readonly string _outside = Directory.CreateTempSubdirectory("uct-out-").FullName;

    private string Source => Path.Combine(_dir, "Steps.cs");

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync()
    {
        foreach (string directory in (string[])[_dir, _outside])
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        return ValueTask.CompletedTask;
    }

    private string InDir(string name) => Path.Combine(_dir, name);

    // The names of the files of a directory: the host of the lab may append to its log, and the sizes of
    // the other files are not the point here.
    private static string[] Names(string directory)
    {
        return
        [
            .. Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(directory, path))
                .Order(StringComparer.Ordinal),
        ];
    }

    // Neither the temp directory of the test nor a line of the snapshot of the page may reach a message.
    private void AssertClean(string message)
    {
        Assert.DoesNotContain(_dir, message, StringComparison.Ordinal);
        Assert.DoesNotContain("uct-base-", message, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.GetTempPath(), message, StringComparison.Ordinal);
        Assert.DoesNotContain(_statePath, message, StringComparison.Ordinal);
        string[] pageTexts = ["Description", "Amount", "Vendor", "textbox", "Northwind", "12,480", "- form", "first description"];
        foreach (string pageText in pageTexts)
        {
            Assert.DoesNotContain(pageText, message, StringComparison.Ordinal);
        }
    }

    private static Func<Task<ParkedRun>> Starter(ParkedWorld world) => async () => await ParkedRun.StartAsync(world);

    private async Task<ParkedRun> OpenedAsync()
    {
        ParkedRun run = await _start();
        await run.Test.OpenStepAsync("/");
        return run;
    }

    // ---- tree ----

    [Fact]
    public async Task ExpectTree_NoBaseline_FailsWithTheNoBaselineLineAndWritesTheReceivedFileAsync()
    {
        string[] stateBefore = Names(_statePath);
        await using ParkedRun run = await OpenedAsync();

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

        Assert.Equal("no baseline: " + TreeVerified + " (accept " + TreeReceived + ")", message);
        AssertClean(message);
        Assert.Equal([TreeReceived], Names(_dir));
        string received = await File.ReadAllTextAsync(InDir(TreeReceived), TestContext.Current.CancellationToken);
        Assert.Contains("Description", received, StringComparison.Ordinal);
        Assert.Equal(stateBefore, Names(_statePath));
    }

    [Fact]
    public async Task ExpectTree_TheReceivedFileAcceptedByRenaming_PassesAndTheReceivedFileIsGoneAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));
        File.Move(InDir(TreeReceived), InDir(TreeVerified));
        string accepted = await File.ReadAllTextAsync(InDir(TreeVerified), TestContext.Current.CancellationToken);

        await run.Test.ExpectTreeStepAsync(Region, "step1", Source);

        Assert.Equal([TreeVerified], Names(_dir));
        Assert.Equal(accepted, await File.ReadAllTextAsync(InDir(TreeVerified), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExpectTree_AnOlderReceivedFile_IsReplacedOnAFailureAndDeletedOnAPassAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        await File.WriteAllTextAsync(InDir(TreeReceived), "OLD RUN", TestContext.Current.CancellationToken);

        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));
        Assert.DoesNotContain("OLD RUN", await File.ReadAllTextAsync(InDir(TreeReceived), TestContext.Current.CancellationToken), StringComparison.Ordinal);

        File.Move(InDir(TreeReceived), InDir(TreeVerified));
        await File.WriteAllTextAsync(InDir(TreeReceived), "OLD RUN", TestContext.Current.CancellationToken);
        await run.Test.ExpectTreeStepAsync(Region, "step1", Source);
        Assert.Equal([TreeVerified], Names(_dir));
    }

    [Fact]
    public async Task ExpectTree_ThePageChanged_FailsWithTreeDiffersAndTheReceivedFileStaysAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        string accepted = await AcceptedTreeAsync(run);
        await run.Test.SetStepAsync("css:#desc", "a changed description");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

        Assert.Equal("tree differs: baseline=LabParked.step1", message);
        AssertClean(message);
        Assert.Equal([TreeReceived, TreeVerified], Names(_dir));
        Assert.DoesNotContain("a changed description", accepted, StringComparison.Ordinal);
        Assert.Equal(accepted, await File.ReadAllTextAsync(InDir(TreeVerified), TestContext.Current.CancellationToken));
        Assert.Contains("a changed description", await File.ReadAllTextAsync(InDir(TreeReceived), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    // Takes the snapshot of the region as the baseline of step1 and proves that it passes; returns its text.
    private async Task<string> AcceptedTreeAsync(ParkedRun run, string region = Region)
    {
        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(region, "step1", Source));
        File.Move(InDir(TreeReceived), InDir(TreeVerified));
        await run.Test.ExpectTreeStepAsync(region, "step1", Source);
        return await File.ReadAllTextAsync(InDir(TreeVerified), TestContext.Current.CancellationToken);
    }

    // ---- tree: equality, not a template match ----

    [Fact]
    public async Task ExpectTree_ARegionThatGainedAnElement_FailsWithTreeDiffersAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        // The whole page is the region: the save adds the text of the toast to it, content the baseline lacks.
        const string body = "css:body";
        string accepted = await AcceptedTreeAsync(run, body);
        await run.Test.ActStepAsync("role:button[name=\"Save\"]");
        await run.Test.ExpectNetStepAsync("*save*", path: null, 1, new NetExpect("POST", 200));

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(body, "step1", Source));

        Assert.Equal("tree differs: baseline=LabParked.step1", message);
        AssertClean(message);
        Assert.Equal([TreeReceived, TreeVerified], Names(_dir));
        Assert.DoesNotContain("Document saved", accepted, StringComparison.Ordinal);
        Assert.Equal(accepted, await File.ReadAllTextAsync(InDir(TreeVerified), TestContext.Current.CancellationToken));
        Assert.Contains("Document saved", await File.ReadAllTextAsync(InDir(TreeReceived), TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpectTree_ATextboxThatGotAValue_FailsWithTreeDiffersAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        _ = await AcceptedTreeAsync(run);
        await run.Test.SetStepAsync("css:#desc", "typed after the baseline");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

        Assert.Equal("tree differs: baseline=LabParked.step1", message);
    }

    [Theory]
    [InlineData("crlf")]
    [InlineData("no-trailing-newline")]
    [InlineData("bom")]
    [InlineData("crlf-bom-no-trailing-newline")]
    public async Task ExpectTree_ABaselineWithOtherLineEndsOrABom_StillPassesAsync(string variant)
    {
        await using ParkedRun run = await OpenedAsync();
        string accepted = await AcceptedTreeAsync(run);
        string text = accepted.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (variant.Contains("crlf", StringComparison.Ordinal))
        {
            text = text.Replace("\n", "\r\n", StringComparison.Ordinal);
        }

        if (variant.Contains("no-trailing", StringComparison.Ordinal))
        {
            text = text.TrimEnd('\r', '\n');
        }

        byte[] bytes = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);
        if (variant.Contains("bom", StringComparison.Ordinal))
        {
            bytes = [0xEF, 0xBB, 0xBF, .. bytes];
        }

        await File.WriteAllBytesAsync(InDir(TreeVerified), bytes, TestContext.Current.CancellationToken);

        await run.Test.ExpectTreeStepAsync(Region, "step1", Source);

        Assert.Equal([TreeVerified], Names(_dir));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(InDir(TreeVerified), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ExpectTree_ABaselineThatIsNotEqualAtOneLine_FailsEvenWhenItIsAPrefixAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        string accepted = await AcceptedTreeAsync(run);
        string[] lines = accepted.TrimEnd('\r', '\n').Split('\n');
        Assert.True(lines.Length > 1);
        await File.WriteAllTextAsync(InDir(TreeVerified), string.Join('\n', lines[..^1]) + "\n", TestContext.Current.CancellationToken);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

        Assert.Equal("tree differs: baseline=LabParked.step1", message);
    }

    [Fact]
    public async Task ExpectTree_ARegionThatIsNotThere_FailsWithTheLineOfTheHostAndWritesNothingAsync()
    {
        await using ParkedRun run = await OpenedAsync();

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync("css:#nope", "step1", Source));

        Assert.Equal("not found: css:#nope", message);
        Assert.Empty(Names(_dir));
    }

    [Theory]
    [InlineData((1024L * 1024) + 1)]
    [InlineData(5L * 1024 * 1024)]
    public async Task ExpectTree_AnOversizedBaseline_IsBadAndNeitherReadNorReplacedAsync(long size)
    {
        await using ParkedRun run = await OpenedAsync();
        await File.WriteAllBytesAsync(InDir(TreeVerified), new byte[size], TestContext.Current.CancellationToken);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

        Assert.Equal("bad baseline: " + TreeVerified, message);
        AssertClean(message);
        Assert.Equal([TreeVerified], Names(_dir));
        Assert.Equal(size, new FileInfo(InDir(TreeVerified)).Length);
    }

    // ---- tree: the settled snapshot, an empty baseline, a snapshot over the cap (fix #45 items 4 and 6) ----

    // The region ticks every 25 ms for two seconds after the click, then stops on "settled": the received file of a
    // step without a baseline holds the state the region settled on, not the one of the moment of the step.
    // Fails on 848a290 (the received file holds a tick).
    [Fact]
    public async Task ExpectTree_NoBaseline_TheReceivedFileHoldsTheSettledRegionAsync()
    {
        await using ParkedRun run = await _start();
        await run.Test.OpenStepAsync("/__settle");
        await run.Test.ActStepAsync("css:#go");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync("css:#late", "step1", Source));

        Assert.Equal("no baseline: " + TreeVerified + " (accept " + TreeReceived + ")", message);
        string received = await File.ReadAllTextAsync(InDir(TreeReceived), TestContext.Current.CancellationToken);
        Assert.Contains("settled", received, StringComparison.Ordinal);
        Assert.DoesNotContain("tick", received, StringComparison.Ordinal);
        Assert.DoesNotContain("idle", received, StringComparison.Ordinal);
    }

    // A baseline that is empty once the line ends and the byte order mark are taken off asserts nothing.
    // Fails on 848a290 (tree differs, and a received file is written).
    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("bom")]
    [InlineData("bom\r\n")]
    public async Task ExpectTree_AnEmptyBaseline_IsBadBaselineAndNoReceivedFileIsWrittenAsync(string text)
    {
        byte[] bytes = text.StartsWith("bom", StringComparison.Ordinal)
            ? [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.ASCII.GetBytes(text[3..])]
            : System.Text.Encoding.ASCII.GetBytes(text);
        await using ParkedRun run = await OpenedAsync();
        await File.WriteAllBytesAsync(InDir(TreeVerified), bytes, TestContext.Current.CancellationToken);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

        Assert.Equal("bad baseline: " + TreeVerified, message);
        AssertClean(message);
        Assert.Equal([TreeVerified], Names(_dir));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(InDir(TreeVerified), TestContext.Current.CancellationToken));
    }

    // A snapshot over the cap of a baseline is not written, and the received file of an older run is gone: it never
    // passes for the snapshot of this run. Fails on 848a290 (the older file stays).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpectTree_AnOversizedSnapshot_LeavesNoOlderReceivedFileAsync(bool withBaseline)
    {
        await using ParkedRun run = await _start();
        await run.Test.OpenStepAsync("/__bigtree");
        await File.WriteAllTextAsync(InDir(TreeReceived), "OLD RUN", TestContext.Current.CancellationToken);
        if (withBaseline)
        {
            await File.WriteAllTextAsync(InDir(TreeVerified), "- paragraph: other\n", TestContext.Current.CancellationToken);
        }

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync("css:#bigtext", "step1", Source));

        Assert.Equal("baseline io failed: " + TreeReceived, message);
        AssertClean(message);
        string[] left = withBaseline ? [TreeVerified] : [];
        Assert.Equal(left, Names(_dir));
    }

    [Fact]
    public async Task ExpectTree_ABaselineThatIsNotUtf8_IsBadAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        await File.WriteAllBytesAsync(InDir(TreeVerified), [0xFF, 0xFE, 0xFD, 0xC0, 0x80], TestContext.Current.CancellationToken);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

        Assert.Equal("bad baseline: " + TreeVerified, message);
        Assert.Equal([TreeVerified], Names(_dir));
    }

    // ---- shot ----

    [Fact]
    public async Task ExpectShot_NoBaseline_FailsWithTheNoBaselineLineAndWritesThePictureAsync()
    {
        string[] stateBefore = Names(_statePath);
        await using ParkedRun run = await OpenedAsync();

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, "step1", Source));

        Assert.Equal("no baseline: " + ShotVerified + " (accept " + ShotReceived + ")", message);
        AssertClean(message);
        Assert.Equal([ShotReceived], Names(_dir));
        byte[] picture = await File.ReadAllBytesAsync(InDir(ShotReceived), TestContext.Current.CancellationToken);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], picture[..4]);
        Assert.Equal(stateBefore, Names(_statePath));
    }

    [Fact]
    public async Task ExpectShot_TheReceivedFileAcceptedByRenaming_PassesAndTheReceivedFileIsGoneAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, "step1", Source));
        File.Move(InDir(ShotReceived), InDir(ShotVerified));

        await run.Test.ExpectShotStepAsync(Region, "step1", Source);

        Assert.Equal([ShotVerified], Names(_dir));
    }

    [Fact]
    public async Task ExpectShot_ThePageChanged_FailsWithTheDiffLineAndTheReceivedFileStaysAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, "step1", Source));
        File.Move(InDir(ShotReceived), InDir(ShotVerified));
        byte[] accepted = await File.ReadAllBytesAsync(InDir(ShotVerified), TestContext.Current.CancellationToken);
        await run.Test.SetStepAsync("css:#desc", "a changed description of the order");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, "step1", Source));

        ShotDiffResult diff = ShotDiff.Compare(InDir(ShotVerified), InDir(ShotReceived), tolerance: 0);
        Assert.Equal(ShotDiffKind.Different, diff.Kind);
        Assert.Equal(ShotDiff.Format(diff) + " baseline=LabParked.step1", message);
        AssertClean(message);
        Assert.Equal([ShotReceived, ShotVerified], Names(_dir));
        Assert.Equal(accepted, await File.ReadAllBytesAsync(InDir(ShotVerified), TestContext.Current.CancellationToken));
    }

    // ---- the names and the directory ----

    [Theory]
    [InlineData("../x")]
    [InlineData("step")]
    [InlineData("step1/..")]
    [InlineData("Step1")]
    [InlineData("step-1")]
    [InlineData("step 1")]
    [InlineData("step1.png")]
    [InlineData("step1234567890")]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("step١")]
    public async Task ABadBaselineName_FailsBeforeAnyFileIsWrittenAsync(string baseline)
    {
        await using ParkedRun run = await OpenedAsync();

        string tree = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, baseline, Source));
        string shot = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, baseline, Source));

        Assert.Equal("bad baseline name", tree);
        Assert.Equal("bad baseline name", shot);
        Assert.Empty(Names(_dir));
    }

    [Fact]
    public async Task ABaselineNameOfNineDigits_IsGoodAsync()
    {
        await using ParkedRun run = await OpenedAsync();

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step123456789", Source));

        Assert.Equal("no baseline: LabParked.step123456789.tree.verified.yml (accept LabParked.step123456789.tree.received.yml)", message);
    }

    [Fact]
    public async Task ASourceFileWithoutAUsableDirectory_FailsWithNoBaselineDirectoryAsync()
    {
        await using ParkedRun run = await OpenedAsync();
        string[] sources =
        [
            string.Empty,
            "Steps.cs",
            Path.Combine("relative", "Steps.cs"),
            Path.Combine(_dir, "missing", "Steps.cs"),
            InDir(Path.Combine("a", "b", "Steps.cs")),
        ];

        foreach (string source in sources)
        {
            string tree = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", source));
            string shot = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, "step1", source));

            Assert.Equal("no baseline directory", tree);
            Assert.Equal("no baseline directory", shot);
        }

        Assert.Empty(Names(_dir));
        Assert.False(Directory.Exists(InDir("missing")));
    }

    // ---- links ----

    [Theory]
    [InlineData(true, TreeVerified, false)]
    [InlineData(true, TreeReceived, false)]
    [InlineData(false, ShotVerified, false)]
    [InlineData(false, ShotReceived, false)]
    [InlineData(true, TreeVerified, true)]
    [InlineData(true, TreeReceived, true)]
    [InlineData(false, ShotVerified, true)]
    [InlineData(false, ShotReceived, true)]
    public async Task ABaselineOrReceivedFileThatIsALink_IsRefusedAndItsTargetIsLeftAloneAsync(bool tree, string linkName, bool dangling)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links");
        string target = Path.Combine(_outside, Path.GetFileName(_dir) + "-target.bin");
        DateTime written = default;
        if (!dangling)
        {
            await File.WriteAllTextAsync(target, "TARGET CONTENT THAT MUST STAY", TestContext.Current.CancellationToken);
            written = File.GetLastWriteTimeUtc(target);
        }

        try
        {
            _ = File.CreateSymbolicLink(InDir(linkName), target);
            await using ParkedRun run = await OpenedAsync();

            string message = await ParkedAssert.FailureAsync(async () =>
            {
                if (tree)
                {
                    await run.Test.ExpectTreeStepAsync(Region, "step1", Source);
                    return;
                }

                await run.Test.ExpectShotStepAsync(Region, "step1", Source);
            });

            Assert.Equal("bad baseline: " + linkName, message);
            AssertClean(message);
            if (dangling)
            {
                Assert.False(File.Exists(target));
            }
            else
            {
                Assert.Equal("TARGET CONTENT THAT MUST STAY", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
                Assert.Equal(written, File.GetLastWriteTimeUtc(target));
            }

            Assert.Equal([linkName], Names(_dir));
            Assert.NotNull(new FileInfo(InDir(linkName)).LinkTarget);
        }
        finally
        {
            if (File.Exists(target))
            {
                File.Delete(target);
            }
        }
    }

    [Fact]
    public async Task ABaselineDirectoryThatIsALink_FailsWithNoBaselineDirectoryAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links");
        string link = Path.Combine(_outside, Path.GetFileName(_dir) + "-dirlink");
        _ = Directory.CreateSymbolicLink(link, _dir);
        try
        {
            await using ParkedRun run = await OpenedAsync();
            string source = Path.Combine(link, "Steps.cs");

            string tree = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", source));
            string shot = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, "step1", source));

            Assert.Equal("no baseline directory", tree);
            Assert.Equal("no baseline directory", shot);
            Assert.Empty(Names(_dir));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    // The verified file is a plain file when the baseline is made and a link when it is read: the read
    // looks again. The type is internal to the library, so the test reaches it by name; no timing is involved.
    [Fact]
    public async Task AVerifiedFileSwappedForALinkAfterTheLook_IsRefusedAtTheReadAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links");
        string target = Path.Combine(_outside, Path.GetFileName(_dir) + "-swap.bin");
        await File.WriteAllTextAsync(target, "SWAP TARGET", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(InDir(TreeVerified), "- form", TestContext.Current.CancellationToken);
        try
        {
            Type type = typeof(Uicheck.Testing.NetExpect).Assembly.GetType("Uicheck.Testing.ParkedBaseline", throwOnError: true)!;
            object baseline = type.GetMethod("Of", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .Invoke(null, ["LabParked", "step1", Source, ".tree", ".yml"])!;
            System.Reflection.MethodInfo has = type.GetMethod("HasVerified", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            System.Reflection.MethodInfo read = type.GetMethod("ReadVerifiedText", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            Assert.Equal(true, has.Invoke(baseline, parameters: null));

            File.Delete(InDir(TreeVerified));
            _ = File.CreateSymbolicLink(InDir(TreeVerified), target);

            System.Reflection.TargetInvocationException thrown =
                Assert.Throws<System.Reflection.TargetInvocationException>(() => read.Invoke(baseline, parameters: null));
            NUnit.Framework.AssertionException failure = Assert.IsType<NUnit.Framework.AssertionException>(thrown.InnerException);
            Assert.Equal("bad baseline: " + TreeVerified, failure.Message);
            Assert.Equal("SWAP TARGET", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(target);
        }
    }

    [Fact]
    public async Task AReceivedLinkOfALaterRun_IsRefusedAndNotWrittenThroughAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix links");
        await using ParkedRun run = await OpenedAsync();
        _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));
        File.Move(InDir(TreeReceived), InDir(TreeVerified));
        string target = Path.Combine(_outside, Path.GetFileName(_dir) + "-late.bin");
        await File.WriteAllTextAsync(target, "LATE TARGET", TestContext.Current.CancellationToken);

        try
        {
            // A later run finds the received name taken by a link: it is refused, not written through.
            _ = File.CreateSymbolicLink(InDir(TreeReceived), target);
            await run.Test.SetStepAsync("css:#desc", "changed");

            string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));

            Assert.Equal("bad baseline: " + TreeReceived, message);
            Assert.Equal("LATE TARGET", await File.ReadAllTextAsync(target, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(target);
        }
    }

    // ---- nothing else is written ----

    [Fact]
    public async Task AWholeCycle_WritesOnlyTheTwoFilesOfTheTempDirectory_NothingElseAnywhereAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the temp directory of Windows holds files of other programs");
        string[] stateBefore = Names(_statePath);
        string[] configBefore = Names(_configDirectory);
        string[] tempBefore = ParkedSandbox.TempFiles();
        await using (ParkedRun run = await OpenedAsync())
        {
            _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectTreeStepAsync(Region, "step1", Source));
            _ = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectShotStepAsync(Region, "step1", Source));
            File.Move(InDir(TreeReceived), InDir(TreeVerified));
            File.Move(InDir(ShotReceived), InDir(ShotVerified));
            await run.Test.ExpectTreeStepAsync(Region, "step1", Source);
            await run.Test.ExpectShotStepAsync(Region, "step1", Source);
        }

        Assert.Equal([TreeVerified, ShotVerified], Names(_dir));
        Assert.Equal(stateBefore, Names(_statePath));
        Assert.Equal(configBefore, Names(_configDirectory));
        Assert.Equal(tempBefore, ParkedSandbox.TempFiles());
    }
}
