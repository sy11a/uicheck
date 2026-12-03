using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Parked.Replay.Tests;

// The press helper of a parked test, as park writes it (the key first, then the address when the step had one): it
// does on the keyboard lab what the press command of the host does, and fails with the line the host answers.
[Collection(ParkedSerial.Name)]
public sealed class ParkedReplayPressTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string NoPage = "no page: OpenAsync comes first";

    private readonly ParkedWorld _world = fixture.World;
    private readonly LabHost _lab = fixture.World.Lab;

    // Fails without the press helper; with it, a press with an address reaches the element of the address, as the
    // host's press does: the key logs of both pages read the same.
    [Fact]
    public async Task Press_WithAnAddress_ReachesTheElementAsTheHostDoesAsync()
    {
        string session = "replay-press-" + Guid.NewGuid().ToString("N")[..8];
        Assert.Equal(0, (await _lab.AskAsync(session, "open", FixtureServer.KeysPath)).Code);
        HostReply host = await _lab.AskAsync(session, "press", "F2", "css:#grid");
        HostReply last = await _lab.AskAsync(session, "get", "css:#last");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.KeysPath);

        await run.Test.PressAsync("F2", "css:#grid");

        Assert.Equal(("pressed F2 on css:#grid", 0), (host.Line, host.Code));
        Assert.Equal("p\"key=F2 ctrl=0 shift=0 alt=0 meta=0 target=grid\"", last.Line);
        await run.Test.ExpectGetAsync(last.Line, "css:#last");
    }

    // Fails without the press helper; with it, a press without an address goes to the focused field: the character
    // lands in it, and Control+s reaches the shortcut of the toolbar.
    [Fact]
    public async Task Press_WithoutAnAddress_GoesToTheFocusedElementAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.KeysPath);

        await run.Test.PressAsync("q");
        await run.Test.PressAsync("Control+s");

        await run.Test.ExpectGetAsync("p\"q\"", "css:#name");
        await run.Test.ExpectGetAsync("p\"1\"", "css:#saved");
        await run.Test.ExpectGetAsync("p\"key=s ctrl=1 shift=0 alt=0 meta=0 target=name\"", "css:#last");
    }

    // Fails without the press helper. The editor stops its first Escape; the second, to the focus, reaches the screen.
    [Fact]
    public async Task Press_EscapeTwiceInTheEditor_ReplaysBothLayersAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.KeysPath);

        await run.Test.PressAsync("Escape", "css:#editor");
        await run.Test.ExpectGetAsync("p\"0 last=none\"", "css:#screen");
        await run.Test.PressAsync("Escape");

        await run.Test.ExpectGetAsync("p\"done\"", "css:#edit-state");
        await run.Test.ExpectGetAsync("p\"1 last=Escape\"", "css:#screen");
    }

    // Fails without the press helper. A bad key, an address that misses and too many words fail the step with the line
    // the host answers for the same words, and a bad key never reaches the page.
    [Theory]
    [InlineData("ctrl+s")]
    [InlineData("ctrl+s|css:#name")]
    [InlineData("Escape|css:#nope")]
    [InlineData("Escape|Nothingness")]
    [InlineData("Escape|css:#a|css:#b")]
    public async Task Press_ARefusedStep_FailsWithTheLineOfTheHostAsync(string words)
    {
        string[] args = words.Split('|');
        string session = "replay-press-bad-" + Guid.NewGuid().ToString("N")[..8];
        Assert.Equal(0, (await _lab.AskAsync(session, "open", FixtureServer.KeysPath)).Code);
        HostReply host = await _lab.AskAsync(session, ["press", .. args]);
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.KeysPath);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.PressAsync(args));

        Assert.NotEqual(0, host.Code);
        Assert.Equal(host.Line, message);
        await run.Test.ExpectGetAsync("p\"0\"", "css:#count");
    }

    // A press on an element that cannot take the focus fails its step with the line the host answers, "no focus:
    // <addr>", and no key reaches the page: the focus stays on #name, which holds no text.
    [Fact]
    public async Task Press_OnAnElementThatTakesNoFocus_FailsWithNoFocusAsTheHostDoesAsync()
    {
        string session = "replay-press-nofocus-" + Guid.NewGuid().ToString("N")[..8];
        Assert.Equal(0, (await _lab.AskAsync(session, "open", FixtureServer.KeysPath)).Code);
        HostReply host = await _lab.AskAsync(session, "press", "q", "css:#inert");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenAsync(FixtureServer.KeysPath);

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.PressAsync("q", "css:#inert"));

        Assert.Equal(("no focus: css:#inert", 1), (host.Line, host.Code));
        Assert.Equal(host.Line, message);
        await run.Test.ExpectGetAsync("p\"0\"", "css:#count");
        await run.Test.ExpectGetAsync("p\"\"", "css:#name");
    }

    // Before an open there is no page to press on, with or without an address.
    [Fact]
    public async Task Press_BeforeOpen_FailsWithNoPageAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);

        Assert.Equal(NoPage, await ParkedAssert.FailureAsync(async () => await run.Test.PressAsync("Escape")));
        Assert.Equal(NoPage, await ParkedAssert.FailureAsync(async () => await run.Test.PressAsync("Escape", "css:#name")));
    }
}
