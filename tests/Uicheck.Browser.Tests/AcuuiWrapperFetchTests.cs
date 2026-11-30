using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Browser.Tests;

// A wrapper that is missing, redirected or too large is no wrapper (fix 2, points 1, 3, 4).
public sealed class AcuuiWrapperFetchTests(LoggedInAcuuiLab fixture) : IClassFixture<LoggedInAcuuiLab>
{
    private readonly LabHost _lab = fixture.Lab;

    [Fact]
    public async Task BareWord_OnAScreenWithoutAWrapper_FallsToTheCoreAsync()
    {
        _ = await _lab.AskAsync("w-none", "open", "NOWRAP01");

        HostReply bare = await _lab.AskAsync("w-none", "get", "Lonelytext");
        HostReply field = await _lab.AskAsync("w-none", "get", "Order.Status");

        Assert.DoesNotContain("no wrapper", bare.Line, StringComparison.Ordinal);
        Assert.Contains("Lonelytext", bare.Line, StringComparison.Ordinal);
        Assert.Equal(3, field.Code);
        Assert.Contains("no wrapper for NOWRAP01", field.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrapper_ThatRedirects_IsNotFollowedAsync()
    {
        _ = await _lab.AskAsync("w-redir", "open", "REDIR001");

        HostReply reply = await _lab.AskAsync("w-redir", "get", "Order.Status");

        Assert.Equal(3, reply.Code);
        Assert.Contains("no wrapper for REDIR001", reply.Line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wrapper_AboveFourMegabytes_IsRefusedAsync()
    {
        _ = await _lab.AskAsync("w-big", "open", "BIGWRAP1");

        HostReply reply = await _lab.AskAsync("w-big", "get", "Order.Status");

        Assert.Equal(3, reply.Code);
        Assert.Contains("no wrapper for BIGWRAP1", reply.Line, StringComparison.Ordinal);
    }
}
