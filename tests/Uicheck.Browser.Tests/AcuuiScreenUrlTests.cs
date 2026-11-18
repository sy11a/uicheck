using System.Globalization;
using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// The layer opens the screen itself, <base>Scripts/Screens/<id>.html (#135), and a URL of the shell
// Main?ScreenId=<id> opens that screen too, with a note (#130). The fixture serves the screens there.
public sealed partial class AcuuiScreenUrlTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private const string ScreenPath = "/Scripts/Screens/SO301000.html";
    private const string ShellNote = "; opened the screen, not the shell";
    private const string Leak = "SECRET123";
    private const string LeakQuery = "token=" + Leak;

    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex("^opened SO301000 build=p\"[0-9a-f]{8}\"$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Opened { get; }

    [Fact]
    public async Task Open_ScreenId_ReachesTheScreenFileAsync()
    {
        HostReply open = await _lab.AskAsync("u-id", "open", "SO301000");
        HostReply field = await _lab.AskAsync("u-id", "get", "Order.Status");

        Assert.Equal(0, open.Code);
        Assert.Matches(Opened, open.Line);
        Assert.Contains(ScreenPath, _lab.Fixture.RequestedPaths, StringComparer.Ordinal);
        Assert.Equal(0, field.Code);
        Assert.Equal("p\"Open\"", field.Line);
    }

    [Fact]
    public async Task Open_ScreenIdWithAQuery_ReachesTheScreenWithoutANoteAsync()
    {
        HostReply open = await _lab.AskAsync("u-query", "open", "SO301000?OrderType=SO");
        HostReply field = await _lab.AskAsync("u-query", "get", "Order.Status");

        Assert.Equal(0, open.Code);
        Assert.StartsWith("opened ", open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(ShellNote, open.Line, StringComparison.Ordinal);
        Assert.Equal("p\"Open\"", field.Line);
    }

    [Theory]
    [InlineData("Main?ScreenId=SO301000&OrderType=SO")]
    [InlineData("/(W(1))/Main?screenid=SO301000")]
    public async Task Open_AUrlOfTheShell_OpensTheScreenWithANoteAsync(string shell)
    {
        // The tests of the class share the site, one after the other: count the requests of this one.
        string session = "u-shell-" + shell.Length.ToString(CultureInfo.InvariantCulture);
        int seen = _lab.Fixture.RequestedPaths.Count;
        HostReply open = await _lab.AskAsync(session, "open", _lab.Url(shell).AbsoluteUri);
        string[] requested = [.. _lab.Fixture.RequestedPaths.Skip(seen)];
        HostReply field = await _lab.AskAsync(session, "get", "Order.Status");

        Assert.Equal(0, open.Code);
        Assert.EndsWith(ShellNote, open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("status=", open.Line, StringComparison.Ordinal);
        // The screen page may come from the cache of the browser (max-age): the shell is never asked for.
        Assert.DoesNotContain(requested, path => path.EndsWith("/Main", StringComparison.Ordinal));
        Assert.Equal("p\"Open\"", field.Line);
    }

    // The query, the fragment and the userinfo of a URL of the shell may carry a token: the answer
    // shows the rewrite without them, the note still on it.
    [Theory]
    [InlineData("query")]
    [InlineData("fragment")]
    [InlineData("userinfo")]
    public async Task Open_AShellWithATokenInOnePart_NeverEchoesTheTokenAsync(string part)
    {
        UriBuilder shell = new(_lab.Url("Main?ScreenId=SO301000&OrderType=SO"));
        if (part is "query")
        {
            shell.Query = shell.Query.TrimStart('?') + "&" + LeakQuery;
        }
        else if (part is "fragment")
        {
            shell.Fragment = Leak;
        }
        else
        {
            shell.UserName = "agent";
            shell.Password = Leak;
        }

        string target = shell.Uri.AbsoluteUri;
        Assert.Contains(Leak, target, StringComparison.Ordinal);

        HostReply open = await _lab.AskAsync("u-leak-" + part, "open", target);

        Assert.Equal(0, open.Code);
        Assert.EndsWith(ShellNote, open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain(Leak, open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("token=", open.Line, StringComparison.Ordinal);
        Assert.DoesNotContain("agent", open.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Open_AScreenIdWithATokenInTheQuery_ShowsTheBareIdAsync()
    {
        HostReply open = await _lab.AskAsync("u-leak-id", "open", "SO301000?OrderType=SO&" + LeakQuery);

        Assert.Equal(0, open.Code);
        Assert.Matches(Opened, open.Line);
        Assert.DoesNotContain(Leak, open.Line, StringComparison.Ordinal);
    }

    // The same server under another host name is another origin: the core opens the shell as typed.
    [Fact]
    public async Task Open_AShellOfAnotherOrigin_IsOpenedAsTypedWithoutANoteAsync()
    {
        string other = "http://localhost:" + _lab.Fixture.BaseAddress.Port.ToString(CultureInfo.InvariantCulture) + "/Main?ScreenId=SO301000";

        HostReply open = await _lab.AskAsync("u-other", "open", other);

        Assert.DoesNotContain(ShellNote, open.Line, StringComparison.Ordinal);
        Assert.Contains("/Main", open.Line, StringComparison.Ordinal);
        Assert.Contains("status=404", open.Line, StringComparison.Ordinal);
    }
}
