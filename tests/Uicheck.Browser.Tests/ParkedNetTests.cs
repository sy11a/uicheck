using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Browser.Tests;

// The net helper of a parked test: the requests of the page as the net command lists them, asserted by
// the method, the status and the value token, and never named in a failure line (decision 0002 B7, B11).
[Collection(ParkedSerial.Name)]
public sealed partial class ParkedNetTests(ParkedCoreLab fixture) : IClassFixture<ParkedCoreLab>
{
    private const string Save = "role:button[name=\"Save\"]";

    // The step names no JSON path.
    private const string? NoPath = null;

    private readonly ParkedWorld _world = fixture.World;

    [GeneratedRegex(@" status=(?<token>.+)$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex StatusToken { get; }

    // What the host prints for the value of the status of the save: the token the journal holds.
    private async Task<string> HostTokenAsync(string session)
    {
        _ = await _world.Lab.AskAsync(session, "open", "/");
        _ = await _world.Lab.AskAsync(session, "act", Save);
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        HostReply net = await _world.Lab.AskAsync(session, "net", "*save*", "status");
        Assert.Equal(0, net.Code);
        Match match = StatusToken.Match(net.Line);
        Assert.True(match.Success, net.Line);
        return match.Groups["token"].Value;
    }

    // Everything a failure line may not hold: the URL, its query, a header, a body.
    private static void AssertNoRequestDetail(string message)
    {
        foreach (string forbidden in new[]
        {
            "127.0.0.1", "http", "/api/save", "token", "secret", "?", "content-type", "application/json",
            "{\"", "\"build\"", "Content-Length",
        })
        {
            Assert.DoesNotContain(forbidden, message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task ExpectNet_ASaveRightAfterTheClick_PassesWithTheTokenTheHostPrintsAsync()
    {
        string token = await HostTokenAsync("net-token");
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        // The click answers before its request is done: the helper waits for the answer of the save.
        await run.Test.ActStepAsync(Save);
        await run.Test.ExpectNetStepAsync("*save*", "status", 1, new NetExpect("POST", 200, token));

        Assert.Equal("p\"Saved\"", token);
    }

    [Fact]
    public async Task ExpectNet_ASaveWithoutAValue_PassesOnMethodAndStatusAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        await run.Test.ActStepAsync(Save);
        await run.Test.ExpectNetStepAsync("*save*", NoPath, 1, new NetExpect("POST", 200));
        await run.Test.ExpectNetStepAsync("*save*", "status", 1);
    }

    [Fact]
    public async Task ExpectNet_ABrokenSave_FailsOnTheStatusAndKeepsTheBodyOutOfTheLineAsync()
    {
        await _world.Lab.Fixture.BreakSaveAsync();
        try
        {
            string token = await HostTokenAsync("net-broken");
            await using ParkedRun run = await ParkedRun.StartAsync(_world);
            await run.Test.OpenStepAsync("/");
            await run.Test.ActStepAsync(Save);

            string message = await ParkedAssert.FailureAsync(
                async () => await run.Test.ExpectNetStepAsync("*save*", "status", 1, new NetExpect("POST", 200, "p\"Saved\"")));

            Assert.Equal("p\"Error\"", token);
            Assert.Contains("net match 1: status", message, StringComparison.Ordinal);
            Assert.Contains("500", message, StringComparison.Ordinal);
            Assert.DoesNotContain("Error", message, StringComparison.Ordinal);
            AssertNoRequestDetail(message);

            // The same save with the status it really has: the step passes.
            await run.Test.ExpectNetStepAsync("*save*", "status", 1, new NetExpect("POST", 500, token));
        }
        finally
        {
            await _world.Lab.Fixture.ResetSwitchesAsync();
        }
    }

    [Fact]
    public async Task ExpectNet_AWrongCount_FailsOnTheNumberOfTheMatchesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");
        await run.Test.ActStepAsync(Save);

        string tooMany = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*save*", NoPath, 2, new NetExpect("POST", 200)));
        string tooFew = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*save*", NoPath, 0));

        Assert.Contains("net: the number of the matches", tooMany, StringComparison.Ordinal);
        Assert.Contains("net: the number of the matches", tooFew, StringComparison.Ordinal);
        AssertNoRequestDetail(tooMany);
        AssertNoRequestDetail(tooFew);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    public async Task ExpectNet_MoreExpectsThanTheCount_FailsBeforeLookingAtTheRequestsAsync(int count, int listed)
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");
        await run.Test.ActStepAsync(Save);
        NetExpect[] expected = [.. Enumerable.Repeat(new NetExpect("POST", 200), listed)];

        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*save*", NoPath, count, expected));

        Assert.Equal("net: more matches expected than the count", message);
    }

    [Fact]
    public async Task ExpectNet_CountZeroWithNoMatch_PassesAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        await run.Test.ExpectNetStepAsync("*nothing-like-this*", NoPath, 0);
    }

    [Fact]
    public async Task ExpectNet_AStringAndABareWord_AreNotTheSameValueTokenAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");
        await run.Test.ActStepAsync(Save);

        // The string is quoted as text of the page, the bare word is not: a string and a word differ.
        await run.Test.ExpectNetStepAsync("*save*", "status", 1, new NetExpect("POST", 200, "p\"Saved\""));
        string bare = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*save*", "status", 1, new NetExpect("POST", 200, "Saved")));
        Assert.Contains("net match 1: status", bare, StringComparison.Ordinal);

        // A number is a bare token: the quoted number is another value.
        await run.Test.ExpectNetStepAsync("*save*", "id", 1, new NetExpect("POST", 200, "10042"));
        string quoted = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*save*", "id", 1, new NetExpect("POST", 200, "p\"10042\"")));
        Assert.Contains("net match 1: id", quoted, StringComparison.Ordinal);

        // A path the body does not have says so, as the host does.
        await run.Test.ExpectNetStepAsync("*save*", "nothing.here", 1, new NetExpect("POST", 200, "missing"));
    }

    [Fact]
    public async Task ExpectNet_AValueWithoutAPath_FailsWithoutNamingTheRequestAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");
        await run.Test.ActStepAsync(Save);

        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*save*", NoPath, 1, new NetExpect("POST", 200, "p\"Saved\"")));

        Assert.Equal("net match 1: a value needs a JSON path", message);
    }

    [Fact]
    public async Task ExpectNet_AWrongMethod_FailsOnTheMethodAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");
        await run.Test.ActStepAsync(Save);

        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*save*", NoPath, 1, new NetExpect("GET", 200)));

        Assert.Contains("net match 1: method", message, StringComparison.Ordinal);
        AssertNoRequestDetail(message);
    }

    [Fact]
    public async Task ExpectNet_AnEmptyGlob_FailsWithTheLineOfTheHostAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");
        HostReply host = await _world.Lab.AskAsync("net-glob", "net");

        string message = await ParkedAssert.FailureAsync(async () => await run.Test.ExpectNetStepAsync(string.Empty, NoPath, 0));

        Assert.Equal("net needs a glob", host.Line);
        Assert.Equal(host.Line, message);
    }

    [Fact]
    public async Task ExpectNet_ARequestWithAQueryAndAnAnswer_NeverPutsTheQueryOrTheBodyInAFailureAsync()
    {
        await using ParkedRun run = await ParkedRun.StartAsync(_world);
        await run.Test.OpenStepAsync("/");

        // The refresh button asks for /__build?token=secret and the server answers a JSON body.
        await run.Test.ActStepAsync("css:#btn-refresh");
        string message = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*__build*", "build", 1, new NetExpect("GET", 500, "p\"b1\"")));
        string wrongValue = await ParkedAssert.FailureAsync(
            async () => await run.Test.ExpectNetStepAsync("*__build*", "build", 1, new NetExpect("GET", 200, "p\"b9\"")));

        // The glob matches the path and the query of the request, and the step passes with the real values.
        await run.Test.ExpectNetStepAsync("*__build?token=*", "build", 1, new NetExpect("GET", 200, "p\"b1\""));
        Assert.Contains("net match 1: status", message, StringComparison.Ordinal);
        Assert.Contains("net match 1: build", wrongValue, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("127.0.0.1", message, StringComparison.Ordinal);
        Assert.DoesNotContain("__build", message, StringComparison.Ordinal);
    }
}
