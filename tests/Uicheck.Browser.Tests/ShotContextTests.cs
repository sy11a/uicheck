using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The pictures of the shot against the shots lab: the options --context (an ancestor), --pad (pixels around the element) and
// --mark (an outline the shot sets and takes away). The size and the price of the answer are those of the picture that is
// delivered, never of the element alone; the mark is gone from the page whatever became of the picture.
public sealed partial class ShotContextTests(LoggedInLab fixture) : IClassFixture<LoggedInLab>
{
    private const string Inner = "css:#inner";
    private const string Panel = "css:#panel";
    private const string NoMark = "css:[data-uicheck-mark]@count";

    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex(@"^(?<path>\S+) (?<w>\d+)x(?<h>\d+) tokens=(?<t>\d+)(?: marked (?<m>\S+))?$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ShotLine { get; }

    private static long Tokens(int width, int height) => (long)Math.Ceiling(width * (double)height / 750d);

    private async Task<(string Line, int Code)> AskAsync(string session, params string[] command)
    {
        HostReply reply = await _lab.AskAsync(session, command);
        return (reply.Line, reply.Code);
    }

    private async Task<string> OpenAsync(string session)
    {
        (string line, int code) = await AskAsync(session, "open", FixtureServer.ShotsPath);
        Assert.True(code is 0, line);
        return session;
    }

    // The words of the answer: the picture, its size, its price and the address the mark went around (null when none).
    private readonly record struct Picture(string Path, int Width, int Height, long Tokens, string? Marked);

    private static Picture Delivered((string Line, int Code) answer)
    {
        Assert.Equal(0, answer.Code);
        Match match = ShotLine.Match(answer.Line);
        Assert.True(match.Success, answer.Line);
        int width = int.Parse(match.Groups["w"].Value, CultureInfo.InvariantCulture);
        int height = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
        long tokens = long.Parse(match.Groups["t"].Value, CultureInfo.InvariantCulture);
        Assert.Equal(Tokens(width, height), tokens);
        return new Picture(match.Groups["path"].Value, width, height, tokens, match.Groups["m"].Success ? match.Groups["m"].Value : null);
    }

    private static (int Width, int Height) HeaderOf(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        return (BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20)));
    }

    private int PicturesOf(string session)
    {
        string directory = Path.Combine(_lab.StatePath, "out", session);
        return Directory.Exists(directory) ? Directory.GetFiles(directory, "*.png").Length : 0;
    }

    private async Task AssertNoMarkAsync(string session) =>
        Assert.Equal(("0 (visible 0)", 0), await AskAsync(session, "get", NoMark));
    [Fact]
    public async Task Shot_WithoutOptions_IsThePictureOfTheElementAloneAsync()
    {
        string s = await OpenAsync("shotctx-plain");

        Picture shot = Delivered(await AskAsync(s, "shot", Inner));

        Assert.Equal((80, 30, 4L), (shot.Width, shot.Height, shot.Tokens));
        Assert.Null(shot.Marked);
        Assert.Equal((80, 30), HeaderOf(shot.Path));
    }

    [Fact]
    public async Task Shot_WithContext_IsThePictureOfTheAncestor_SizeAndTokensAreTheContextsAsync()
    {
        string s = await OpenAsync("shotctx-context");

        Picture shot = Delivered(await AskAsync(s, "shot", Inner, "--context", Panel));

        Assert.Equal((300, 200, 80L), (shot.Width, shot.Height, shot.Tokens));
        Assert.Null(shot.Marked);
        Assert.Equal((300, 200), HeaderOf(shot.Path));
        Assert.NotEqual((80, 30), (shot.Width, shot.Height));
        await AssertNoMarkAsync(s);
    }

    [Fact]
    public async Task Shot_WithContextAndMark_SaysWhatItMarkedAndLeavesTheDomAsItWasAsync()
    {
        string s = await OpenAsync("shotctx-context-mark");

        Picture shot = Delivered(await AskAsync(s, "shot", Inner, "--context", Panel, "--mark"));

        Assert.Equal((300, 200, 80L, Inner), (shot.Width, shot.Height, shot.Tokens, shot.Marked));
        await AssertNoMarkAsync(s);
    }

    [Theory]
    [InlineData("0", 80, 30)]
    [InlineData("10", 100, 50)]
    [InlineData("40", 160, 110)]
    public async Task Shot_WithPad_GrowsThePictureOnEverySideAsync(string pad, int width, int height)
    {
        string s = await OpenAsync("shotctx-pad-" + pad);

        Picture shot = Delivered(await AskAsync(s, "shot", Inner, "--pad", pad));

        Assert.Equal((width, height), (shot.Width, shot.Height));
        Assert.Null(shot.Marked);
        Assert.Equal((width, height), HeaderOf(shot.Path));
    }

    [Fact]
    public async Task Shot_WithPadPastTheEdgeOfThePage_DeliversTheCutPictureAndSaysItsSizeAsync()
    {
        string s = await OpenAsync("shotctx-pad-edge");

        // The corner box is 20x20 at the top left: the padding runs past two edges and the picture is what is there.
        Picture shot = Delivered(await AskAsync(s, "shot", "css:#corner", "--pad", "40"));

        Assert.Equal((60, 60), (shot.Width, shot.Height));
        Assert.Equal((60, 60), HeaderOf(shot.Path));
    }

    [Fact]
    public async Task Shot_WithMarkAlone_GrowsByTheDefaultPaddingAndSaysWhatItMarkedAsync()
    {
        string s = await OpenAsync("shotctx-mark");

        Picture shot = Delivered(await AskAsync(s, "shot", Inner, "--mark"));

        Assert.Equal((160, 110, Inner), (shot.Width, shot.Height, shot.Marked));
        await AssertNoMarkAsync(s);
    }

    [Fact]
    public async Task Shot_WithMarkAndPad_UsesThePadOfItsOwnAsync()
    {
        string s = await OpenAsync("shotctx-mark-pad");

        Picture shot = Delivered(await AskAsync(s, "shot", Inner, "--mark", "--pad", "10"));

        Assert.Equal((100, 50, Inner), (shot.Width, shot.Height, shot.Marked));
    }

    // The options may stand before the address or after it; the answer is the same.
    [Fact]
    public async Task Shot_OptionsBeforeTheAddress_AreTheSameShotAsync()
    {
        string s = await OpenAsync("shotctx-order");

        Picture shot = Delivered(await AskAsync(s, "shot", "--mark", "--pad", "10", Inner));

        Assert.Equal((100, 50, Inner), (shot.Width, shot.Height, shot.Marked));
    }

    [Theory]
    [InlineData("501")]
    [InlineData("-1")]
    [InlineData("many")]
    [InlineData("")]
    [InlineData("1.5")]
    public async Task Shot_WithABadPad_RefusesBeforeAnyPictureAsync(string pad)
    {
        string s = await OpenAsync("shotctx-badpad");

        Assert.Equal((ShotCommand.BadPad, 2), await AskAsync(s, "shot", Inner, "--pad", pad));
        Assert.Equal(0, PicturesOf(s));
    }

    [Fact]
    public async Task Shot_WithPadAtTheEndOfTheWordsAndNoNumber_RefusesTheSameAsync()
    {
        string s = await OpenAsync("shotctx-padlast");

        Assert.Equal((ShotCommand.BadPad, 2), await AskAsync(s, "shot", Inner, "--pad"));
    }

    [Fact]
    public async Task Shot_WithTheLargestPad_IsTheCutPictureOfTheDocumentAsync()
    {
        string s = await OpenAsync("shotctx-pad-max");

        Picture shot = Delivered(await AskAsync(s, "shot", Inner, "--pad", "500"));

        // The box is at (111, 111) (inside the border of the panel) and 80x30 in a document of 800x700: the picture is cut at
        // the left and the top edges.
        Assert.Equal((691, 641), (shot.Width, shot.Height));
    }

    [Fact]
    public async Task Shot_WithContextThatNamesNoAddress_RefusesAsync()
    {
        string s = await OpenAsync("shotctx-noctx");

        Assert.Equal((ShotCommand.NeedsContext, 2), await AskAsync(s, "shot", Inner, "--context"));
    }

    // The precedence the shot decided: an ancestor and a padding never go together, whichever of them is good.
    [Theory]
    [InlineData("10")]
    [InlineData("999")]
    public async Task Shot_WithContextAndPad_RefusesAsync(string pad)
    {
        string s = await OpenAsync("shotctx-both");

        Assert.Equal((ShotCommand.ContextOrPad, 2), await AskAsync(s, "shot", Inner, "--context", Panel, "--pad", pad));
        Assert.Equal(0, PicturesOf(s));
    }

    // The strict count of the words does not count the option words; a second address is still one word too many.
    [Fact]
    public async Task Shot_StrictCount_CountsTheAddressesAloneAsync()
    {
        string s = await OpenAsync("shotctx-count");

        Assert.Equal(0, (await AskAsync(s, "shot", Inner, "--context", Panel, "--mark")).Code);
        Assert.Equal(0, (await AskAsync(s, "shot", Inner, "--pad", "10", "--mark")).Code);
        Assert.Equal((ElementCommand.TooManyLine("shot", 2), 2), await AskAsync(s, "shot", Inner, "css:#outside", "--mark"));
    }

    [Fact]
    public async Task Shot_WithAContextThatDoesNotResolve_AnswersItsOwnNotFoundAndTouchesNothingAsync()
    {
        string s = await OpenAsync("shotctx-ctx-missing");

        (string line, int code) = await AskAsync(s, "shot", Inner, "--context", "css:#nothing", "--mark");

        Assert.Equal(("not found: css:#nothing", 1), (line, code));
        Assert.Equal(0, PicturesOf(s));
        await AssertNoMarkAsync(s);
    }

    [Fact]
    public async Task Shot_WithAContextThatIsASuffixRead_RefusesAsync()
    {
        string s = await OpenAsync("shotctx-ctx-suffix");

        Assert.Equal(("suffixes are for reads", 2), await AskAsync(s, "shot", Inner, "--context", "css:#panel@box"));
        Assert.Equal(0, PicturesOf(s));
    }

    [Fact]
    public async Task Shot_PaddedOfAHiddenElement_HasNoBoxToGrowAsync()
    {
        string s = await OpenAsync("shotctx-hidden");

        Assert.Equal(("box hidden", 1), await AskAsync(s, "shot", "css:#hidden", "--pad", "5"));
        Assert.Equal(0, PicturesOf(s));
    }

    // A picture that fails after the element was marked: the attribute is taken away again and no picture is written.
    [Fact]
    public async Task Shot_WhoseMarkedPictureFails_TakesTheMarkAwayAnywayAsync()
    {
        string s = await OpenAsync("shotctx-fails");

        // #empty has no width and no height: the box to take is empty, and the driver refuses the picture.
        (string line, int code) = await AskAsync(s, "shot", "css:#empty", "--pad", "0", "--mark");

        Assert.Equal(("command failed: shot", 3), (line, code));
        Assert.Equal(0, PicturesOf(s));
        await AssertNoMarkAsync(s);
    }
}
