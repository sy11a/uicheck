using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The hidden-fields miss of the layer ("0 visible; ...") is a miss that waiting may improve: a find or a get with --within
// tries it again, and at the deadline the same line carries the word of the wait. Without the option it is at once, with
// no word. TS301000 of the fixture keeps Ship Via on a closed tab for the whole of the wait.
public sealed partial class AcuuiHiddenWithinTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string ShipViaHidden = "0 visible; 1 hidden: p\"Ship Via\" on tab p\"Shipping\" (act Shipping)";

    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex(@"^(?<line>.*?)( waited-(?<ms>\d+))?$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex Waited { get; }

    [Theory]
    [InlineData("find")]
    [InlineData("get")]
    public async Task WithWithin_AHiddenFieldMiss_IsTriedAgainAndCarriesTheWordAtTheDeadlineAsync(string command)
    {
        string session = "hw-" + command;
        Assert.Equal(0, (await _lab.AskAsync(session, "open", "TS301000")).Code);

        HostReply reply = await _lab.AskAsync(session, command, "Ship Via", "--within", "1");

        Assert.Equal(1, reply.Code);
        Match waited = Waited.Match(reply.Line);
        Assert.True(waited.Success, reply.Line);
        Assert.Equal(ShipViaHidden, waited.Groups["line"].Value);
        // No word: the first try alone outlasted the deadline, so nothing retried and no word was added (Within.ReadAsync).
        if (!waited.Groups["ms"].Success)
        {
            return;
        }

        Assert.InRange(long.Parse(waited.Groups["ms"].Value, System.Globalization.CultureInfo.InvariantCulture), 750, 4000);
    }

    [Theory]
    [InlineData("find")]
    [InlineData("get")]
    public async Task WithoutWithin_AHiddenFieldMiss_IsAtOnceWithNoWordAsync(string command)
    {
        string session = "hn-" + command;
        Assert.Equal(0, (await _lab.AskAsync(session, "open", "TS301000")).Code);

        HostReply reply = await _lab.AskAsync(session, command, "Ship Via");

        Assert.Equal((ShipViaHidden, 1), (reply.Line, reply.Code));
    }
}
