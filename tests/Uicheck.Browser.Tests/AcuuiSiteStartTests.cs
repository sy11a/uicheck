using System.Text.RegularExpressions;
using Uicheck.Core.Host;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Browser.Tests;

// The layer has the site of the profile from the start of the host (#34): a get of a layer address,
// the cache and the build marker answer through the layer before any open or map of the host.
public sealed partial class AcuuiSiteStartTests
{
    private const string Wrappers = "/ui/wrappers/";

    [GeneratedRegex("^build=p\"[0-9a-f]{8}\" page=p\"[0-9a-f]{8}\" stale=no ", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LayerCache { get; }

    private static bool IsWrapper(string path) => path.StartsWith(Wrappers, StringComparison.Ordinal);

    // The page of a new session is blank: the first command does not open the base URL, so neither the
    // layer nor the core finds a screen there, and nothing is fetched.
    [Fact]
    public async Task FirstCommandOfTheHost_OnTheBlankPageOfANewSession_IsNotAScreenAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(BasePath: "/screen/SO301000"));

        HostReply field = await lab.AskAsync("first", "get", "Order.Status");
        HostReply cache = await lab.AskAsync("first", "cache");

        Assert.Equal("0 matches: \"Order.Status\"", field.Line);
        Assert.Equal(1, field.Code);
        // The layer has no screen to answer for, and the core has no build settings in the profile.
        Assert.Equal("no build settings for site lab", cache.Line);
        Assert.Equal(2, cache.Code);
        Assert.DoesNotContain(lab.Fixture.RequestedPaths, path => IsWrapper(path));
        Assert.DoesNotContain("/screen/SO301000", lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    // The restart of the browser reopens the base URL (a screen) of a session that never opened a page:
    // the page reaches a screen without any open or map in the host, and the layer answers at once.
    [Fact]
    public async Task BeforeAnyOpenOrMap_AScreenReachedByTheRestart_IsAnsweredByTheLayerAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(BasePath: "/screen/SO301000"));
        string origin = lab.Fixture.BaseAddress.GetLeftPart(UriPartial.Authority);
        _ = await lab.AskAsync("first", "get", "css:body");
        Assert.True(await lab.Browser.RestartAsync(TestContext.Current.CancellationToken));

        HostReply field = await lab.AskAsync("first", "get", "Order.Status");
        HostReply rows = await lab.AskAsync("first", "get", "Details");
        HostReply cache = await lab.AskAsync("first", "cache");

        Assert.Equal("browser restarted: reopened " + origin + "/screen/SO301000, marks lost; p\"Open\"", field.Line);
        Assert.Equal(0, field.Code);
        Assert.Equal("25 rows", rows.Line);
        Assert.Equal(0, rows.Code);

        // The profile has no build: only the layer gives the build of the page and of the server.
        Assert.Matches(LayerCache, cache.Line);
        Assert.Equal(0, cache.Code);
        Assert.Contains("/ui/wrappers/SO301000", lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    [Fact]
    public async Task FirstCommandOfTheHost_OnTheRootBase_IsLeftToTheCoreAndFetchesNoWrapperAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);

        HostReply field = await lab.AskAsync("root", "get", "Order.Status");

        // The root is not a screen: the core finds the text, and finds none.
        Assert.Equal(1, field.Code);
        Assert.Equal("0 matches: \"Order.Status\"", field.Line);
        Assert.DoesNotContain(lab.Fixture.RequestedPaths, path => IsWrapper(path));
    }

    [Fact]
    public async Task ALayerWithoutASite_GetAndCache_AnswerCommandFailedAndFetchNothingAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(
            login: true,
            acuui: true,
            new LabSite(BasePath: "/screen/SO301000", Layer: new SitelessLayer()));

        HostReply get = await lab.AskAsync("none", "get", "Order.Status");
        HostReply cache = await lab.AskAsync("none", "cache");

        Assert.Equal(3, get.Code);
        Assert.Equal("command failed: get", get.Line);
        Assert.Equal(3, cache.Code);
        Assert.Equal("command failed: cache", cache.Line);
        Assert.DoesNotContain(lab.Fixture.RequestedPaths, path => IsWrapper(path));
    }

    // The page moves to another origin: no ask of the layer fetches from that origin, the map
    // included (it fetches from the site of the profile).
    [Fact]
    public async Task APageOnAnotherOrigin_NoWrapperOrBuildIsFetchedFromThatOriginAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);
        await using FixtureServer other = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);

        _ = await lab.AskAsync("off", "open", "SO301000");
        _ = await lab.AskAsync("off", "open", new Uri(other.BaseAddress, "/screen/SO301000").AbsoluteUri);
        HostReply get = await lab.AskAsync("off", "get", "Order.Status");
        HostReply rows = await lab.AskAsync("off", "get", "Details");
        HostReply cache = await lab.AskAsync("off", "cache");
        HostReply map = await lab.AskAsync("off", "map", "SO301000");

        Assert.NotEqual("p\"Open\"", get.Line, StringComparer.Ordinal);
        Assert.NotEqual("25 rows", rows.Line, StringComparer.Ordinal);
        Assert.DoesNotMatch(LayerCache, cache.Line);
        Assert.Equal(0, map.Code);
        Assert.DoesNotContain(other.RequestedPaths, path => IsWrapper(path));
        Assert.Equal(1, other.RequestedPaths.Count(path => path is "/screen/SO301000"));
    }

    // A host name in Unicode is shown in its punycode form: *.localhost reaches the loopback address of
    // the fixture in the browser, so the site really is served under that name.
    [Fact]
    public async Task AUnicodeHost_TheOpenTheClearAndTheRestartShowItInPunycodeAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: false, new LabSite(Host: "bücher.localhost"));
        string origin = "http://xn--bcher-kva.localhost:" + lab.Fixture.BaseAddress.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);

        HostReply open = await lab.AskAsync("idn", "open", "/");
        HostReply clear = await lab.AskAsync("idn", "cache", "clear");
        Assert.True(await lab.Browser.RestartAsync(TestContext.Current.CancellationToken));
        HostReply restarted = await lab.AskAsync("idn", "get", "css:#desc");
        HostReply down = await lab.AskAsync("idn-down", "open", "http://bücher.localhost:1/");

        Assert.Equal(0, open.Code);
        Assert.Equal("opened " + origin + "/", open.Line);
        Assert.Equal(0, clear.Code);
        Assert.Equal("cache cleared origin=" + origin + " context=new", clear.Line);
        Assert.StartsWith("browser restarted: reopened " + origin + "/, marks lost; ", restarted.Line, StringComparison.Ordinal);
        Assert.Equal(3, down.Code);
        Assert.Equal("site unavailable: http://xn--bcher-kva.localhost:1", down.Line);
    }
}
