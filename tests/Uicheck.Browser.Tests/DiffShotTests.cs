using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Core.Shots;
using Xunit;

namespace Uicheck.Browser.Tests;

// Real shot files of the lab page through the diff of the shot command.
public sealed partial class DiffShotTests : IClassFixture<LoggedInLab>
{
    private readonly LabHost _lab;

    public DiffShotTests(LoggedInLab fixture) => _lab = fixture.Lab;

    [GeneratedRegex(@"^(?<path>\S+) (?<w>\d+)x(?<h>\d+) tokens=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ShotLine { get; }

    private async Task<(string Path, string Size)> ShotAsync(string session, string address)
    {
        HostReply reply = await _lab.AskAsync(session, "shot", address);
        Assert.Equal(0, reply.Code);
        Match match = ShotLine.Match(reply.Line);
        Assert.True(match.Success, reply.Line);
        return (match.Groups["path"].Value, match.Groups["w"].Value + "x" + match.Groups["h"].Value);
    }

    [Fact]
    public async Task DiffShot_TwoShotsOfTheSameElement_AreTheSame_AndAShotAfterASetDiffersAtTheSameSizeAsync()
    {
        const string Session = "diff-shot";
        HostReply open = await _lab.AskAsync(Session, "open", "/");
        Assert.Equal(0, open.Code);

        (string first, string size) = await ShotAsync(Session, "css:#hdr");
        (string second, string secondSize) = await ShotAsync(Session, "css:#hdr");
        HostReply set = await _lab.AskAsync(Session, "set", "css:#desc", "a changed description");
        Assert.Equal(0, set.Code);
        (string third, string thirdSize) = await ShotAsync(Session, "css:#hdr");

        Assert.False(string.Equals(first, second, StringComparison.Ordinal), "two shots are two files");
        Assert.Equal(size, secondSize);
        string pixels = PixelsOf(size).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"diff=0 of {pixels} 0.00% size={size}", ShotDiff.Format(ShotDiff.Compare(first, second, 0)));

        // The form keeps its size when the text of an input changes, so the pixel verdict is the one that counts.
        Assert.Equal(size, thirdSize);
        ShotDiffResult changed = ShotDiff.Compare(first, third, 0);
        Assert.Equal(ShotDiffKind.Different, changed.Kind);
        Assert.True(changed.DifferentPixels > 0, ShotDiff.Format(changed));
        Assert.Equal(PixelsOf(size), changed.TotalPixels);
    }

    private static long PixelsOf(string size)
    {
        string[] parts = size.Split('x');
        return long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) *
            long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
    }
}
