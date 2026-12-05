using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Parked.Replay.Tests;

// The frame helper of a parked test, as park writes it (the word of the step): the current frame of the current tab
// becomes the frame of the name, and the addressed steps after it resolve there until frame top. Fails without the
// frame helper: every step reads the top page. An open starts the tab at its top; a new document the site loads keeps
// the frame, which answers frame gone.
[Collection(ParkedSerial.Name)]
public sealed class ParkedReplayFrameTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string NoPage = "no page: OpenAsync comes first";

    private readonly ParkedWorld _world = fixture.World;
    private readonly LabHost _lab = fixture.World.Lab;

    // The steps after a switch read and write the frame; after frame top the top page, which saw none of it.
    [Fact]
    public async Task Frame_SwitchInAndBack_ReplaysTheStepsInTheFrameAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.FramesPath);

        await run.Test.FrameAsync("#x");
        await run.Test.ExpectGetAsync("p\"doc x\"", "css:#who");
        await run.Test.ActAsync("css:#bump");
        await run.Test.SetAsync("css:#name", "hi");
        await run.Test.PressAsync("a", "css:#name");
        await run.Test.ExpectGetAsync("p\"1\"", "css:#count");
        await run.Test.ExpectGetAsync("p\"a\"", "css:#last");
        await run.Test.FrameAsync("top");

        await run.Test.ExpectGetAsync("p\"top\"", "css:#who");
        await run.Test.ExpectGetAsync("p\"0\"", "css:#count");
        await run.Test.ExpectGetAsync("p\"none\"", "css:#last");
    }

    // A nested frame is found from the top, as the host finds it.
    [Fact]
    public async Task Frame_Nested_IsFoundFromTheTopAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.FramesNestPath);

        await run.Test.FrameAsync("#inner");

        await run.Test.ExpectGetAsync("p\"doc deep\"", "css:#who");
    }

    // Words the command does not take and a frame of another origin fail the step with the line the host answers; the
    // current frame stays the top.
    [Theory]
    [InlineData("#")]
    [InlineData("Top")]
    [InlineData("#x|#y")]
    [InlineData("#far")]
    public async Task Frame_ARefusedStep_FailsWithTheLineOfTheHostAsync(string words)
    {
        string[] args = words.Split('|');
        string session = "replay-frame-bad-" + Guid.NewGuid().ToString("N")[..8];
        Assert.Equal(0, (await _lab.AskAsync(session, "open", FixtureServer.FramesFarPath)).Code);
        HostReply host = await _lab.AskAsync(session, ["frame", .. args]);
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.FramesFarPath);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.FrameAsync(args));

        Assert.NotEqual(0, host.Code);
        Assert.Equal(host.Line, message);
        await run.Test.ExpectGetAsync("p\"far\"", "css:#who");
    }

    // A frame that went fails the step that addresses it with frame gone; nothing of the top is read in its place.
    [Fact]
    public async Task Frame_ThatWent_FailsTheNextStepWithFrameGoneAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.FramesPath);
        await run.Test.FrameAsync("#x");
        await run.Test.ActAsync("css:#leave");
        await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetAsync("p\"top\"", "css:#who"));

        Assert.Equal("frame gone: css:#who", message);
    }

    // An open in a frame starts the tab at its top: the steps after it read the top page.
    [Fact]
    public async Task Open_InAFrame_StartsAtTheTopAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.FramesPath);
        await run.Test.FrameAsync("#x");
        await run.Test.ExpectGetAsync("p\"doc x\"", "css:#who");

        await run.Test.OpenAsync(FixtureServer.FramesPath);

        await run.Test.ExpectGetAsync("p\"top\"", "css:#who");
    }

    // The site reloads the page while the test is in a frame: the next step fails with frame gone, never a read of the
    // top; frame top reads the top of the new document.
    [Fact]
    public async Task Frame_AfterTheSiteReloadedThePage_FailsTheNextStepWithFrameGoneAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.FramesPath);
        await run.Test.FrameAsync("#x");
        await run.Test.ActAsync("css:#reload");
        await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectGetAsync("p\"top\"", "css:#who"));
        await run.Test.FrameAsync("top");

        Assert.Equal("frame gone: css:#who", message);
        await run.Test.ExpectGetAsync("p\"top\"", "css:#who");
    }

    // The frame moves to another origin while a step waits for an element only the document of that origin has: the
    // step fails with the line of the host, frame cross-origin; a tree step writes no received file and compares nothing.
    [Theory]
    [InlineData("get")]
    [InlineData("tree")]
    public async Task Frame_ThatMovesToAnotherOriginDuringAStep_FailsItWithFrameCrossOriginAsync(string step)
    {
        string directory = Directory.CreateTempSubdirectory("uct-frame-").FullName;
        try
        {
            await using ParkedRun run = await ParkedRun.StartAsync(_world);
            await run.Test.OpenAsync(FixtureServer.FramesMovePath);
            await run.Test.FrameAsync("#m");
            await run.Test.ActAsync("css:#later");

            string message = await ParkedAssert.FailureAsync(async () =>
            {
                if (step is "get")
                {
                    await run.Test.ExpectGetAsync("p\"there\"", "css:#there");
                }
                else
                {
                    await run.Test.ExpectTreeAsync("css:#there", "step1", Path.Combine(directory, "Steps.cs"));
                }
            });

            Assert.Equal("frame cross-origin: css:#there", message);
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // The current frame turns sandboxed (its URL stays on the origin of the page, its document is one the page may not
    // reach): a get step and a tree step after it fail with the line of the host, frame cross-origin; the get gives no
    // value, the tree writes no received file and compares nothing.
    [Theory]
    [InlineData("get")]
    [InlineData("tree")]
    public async Task Frame_ThatTurnedSandboxed_FailsTheNextStepWithFrameCrossOriginAsync(string step)
    {
        string directory = Directory.CreateTempSubdirectory("uct-frame-").FullName;
        try
        {
            await using ParkedRun run = await ParkedRun.StartAsync(_world);
            await run.Test.OpenAsync(FixtureServer.FramesTurnPath);
            await run.Test.FrameAsync("#t");
            await run.Test.ExpectGetAsync("p\"turner\"", "css:#who");
            await run.Test.ActAsync("css:#seal");
            await Task.Delay(TimeSpan.FromSeconds(3), TimeProvider.System, TestContext.Current.CancellationToken);

            string message = await ParkedAssert.FailureAsync(async () =>
            {
                if (step is "get")
                {
                    await run.Test.ExpectGetAsync("p\"doc sealed\"", "css:#who");
                }
                else
                {
                    await run.Test.ExpectTreeAsync("css:#who", "step1", Path.Combine(directory, "Steps.cs"));
                }
            });

            Assert.Equal("frame cross-origin: css:#who", message);
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    // Before an open there is no page to switch in.
    [Fact]
    public async Task Frame_BeforeOpen_FailsWithNoPageAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        Assert.Equal(NoPage, await ParkedAssert.FailureAsync(async () => await run.Test.FrameAsync("#x")));
    }
}
