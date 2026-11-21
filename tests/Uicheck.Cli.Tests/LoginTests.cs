using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text.Json;
using Uicheck.Fixture;
using Xunit;

namespace Uicheck.Cli.Tests;

// The login command against the lab site of the fixture, with a headless Chromium (decision 0002
// B4). The command runs in this process with the console and the environment redirected, one test at
// a time. The browser needs no window: --headless is the option for tests.
[Collection("console")]
public sealed class LoginTests : IAsyncLifetime
{
    private FixtureServer _server = null!;

    public async ValueTask InitializeAsync() =>
        _server = await FixtureServer.StartAsync(0, [], TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync() => await _server.DisposeAsync();

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Login_Headless_SavesAnOwnerOnlyFileAndPrintsNoCookie()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using CliSandbox sandbox = new() { AllowHeadless = true };
        sandbox.WriteSites(Sites(_server.BaseAddress));

        (int exitCode, string output, string error) = sandbox.Run("login", "lab", "--headless");

        Assert.Equal(0, exitCode);
        Assert.Equal("login saved: lab", output.Trim());
        string file = Path.Combine(sandbox.StateOf("lab"), "storage-state.json");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        Assert.Equal([file], Directory.GetFileSystemEntries(sandbox.StateOf("lab")));
        string[] cookies = CookieValues(file);
        Assert.NotEmpty(cookies);
        foreach (string value in cookies)
        {
            Assert.DoesNotContain(value, output, StringComparison.Ordinal);
            Assert.DoesNotContain(value, error, StringComparison.Ordinal);
        }

        AssertNoStackTrace(output + error);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Login_Check_IsOkWhileTheSessionLivesAndExpiredAfterItIsInvalidated()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using CliSandbox sandbox = new() { AllowHeadless = true };
        sandbox.WriteSites(Sites(_server.BaseAddress));
        (int savedCode, string _, string _) = sandbox.Run("login", "lab", "--headless");
        Assert.Equal(0, savedCode);
        string file = Path.Combine(sandbox.StateOf("lab"), "storage-state.json");
        string[] cookies = CookieValues(file);

        (int okCode, string okOutput, string okError) = sandbox.Run("login", "lab", "--check");
        _server.InvalidateLoginSessions();
        (int expiredCode, string expiredOutput, string expiredError) = sandbox.Run("login", "lab", "--check");

        Assert.Equal(0, okCode);
        Assert.Equal("login ok: lab", okOutput.Trim());
        Assert.Equal(3, expiredCode);
        Assert.Equal("login expired: run uicheck login lab", expiredOutput.Trim());
        foreach (string text in new[] { okOutput, okError, expiredOutput, expiredError })
        {
            AssertNoStackTrace(text);
            foreach (string value in cookies)
            {
                Assert.DoesNotContain(value, text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Login_CheckWithoutAStorageState_IsExpired()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites(_server.BaseAddress));

        (int exitCode, string output, string error) = sandbox.Run("login", "lab", "--check");

        Assert.Equal(3, exitCode);
        Assert.Equal("login expired: run uicheck login lab", output.Trim());
        AssertNoStackTrace(output + error);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void Login_CheckWithAStorageStateThatOthersCanRead_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites(_server.BaseAddress));
        sandbox.MakeStateDirectory("lab");
        string file = Path.Combine(sandbox.StateOf("lab"), "storage-state.json");
        File.WriteAllText(file, "{\"cookies\":[],\"origins\":[]}");
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);

        (int exitCode, string output, string _) = sandbox.Run("login", "lab", "--check");

        Assert.Equal(3, exitCode);
        Assert.Equal("storage state is not owner-only: " + file, output.Trim());
    }

    [Fact]
    public void Login_Headless_WithTheSiteDown_ReportsTheOriginOnly()
    {
        using CliSandbox sandbox = new() { AllowHeadless = true };
        int port = UnusedPort();
        Uri down = new("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/");
        sandbox.WriteSites(Sites(down));

        (int exitCode, string output, string error) = sandbox.Run("login", "lab", "--headless");

        Assert.Equal(3, exitCode);
        Assert.Equal("site unavailable: http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture), output.Trim());
        AssertNoStackTrace(output + error);
        Assert.False(File.Exists(Path.Combine(sandbox.StateOf("lab"), "storage-state.json")));
    }

    // #194: the probe page of a signed-in site does not come within the probe time (10 s): a site timeout, exit 4, with
    // the origin only.
    [Fact]
    public void Login_CheckWhileTheProbePageNeverComes_IsASiteTimeoutWithTheOriginOnly()
    {
        using CliSandbox sandbox = new() { AllowHeadless = true };
        sandbox.WriteSites(Sites(_server.BaseAddress));
        (int savedCode, string _, string _) = sandbox.Run("login", "lab", "--headless");
        Assert.Equal(0, savedCode);
        sandbox.WriteSites(Sites(_server.BaseAddress, "/__hold?token=secret", "#signed-in"));

        (int exitCode, string output, string error) = sandbox.Run("login", "lab", "--check");

        Assert.Equal(4, exitCode);
        Assert.Equal("site timeout: " + Origin(_server.BaseAddress), output.Trim());
        Assert.DoesNotContain("__hold", output + error, StringComparison.Ordinal);
        Assert.DoesNotContain("token", output + error, StringComparison.Ordinal);
        AssertNoStackTrace(output + error);
    }

    // #194: every connection to the probe page is cut: one more try after 2 s, then site unavailable, exit 3.
    [Fact]
    public void Login_CheckWhileEveryProbeConnectionIsCut_TriesTwiceThenSiteUnavailable()
    {
        using CliSandbox sandbox = new() { AllowHeadless = true };
        sandbox.WriteSites(Sites(_server.BaseAddress));
        (int savedCode, string _, string _) = sandbox.Run("login", "lab", "--headless");
        Assert.Equal(0, savedCode);
        sandbox.WriteSites(Sites(_server.BaseAddress, "/__flaky?token=secret", "#up"));
        _server.FlakyDrops = int.MaxValue;

        (int exitCode, string output, string error) = sandbox.Run("login", "lab", "--check");

        Assert.Equal(3, exitCode);
        Assert.Equal("site unavailable: " + Origin(_server.BaseAddress), output.Trim());
        Assert.DoesNotContain("token", output + error, StringComparison.Ordinal);
        AssertNoStackTrace(output + error);
        // Two tries, no third (the fresh browser of the check does not repeat a cut request by itself).
        Assert.Equal(2, _server.RequestedPaths.Count(path => path is "/__flaky"));
    }

    [Fact]
    public void Login_HeadlessWithoutTheTestVariable_IsRefusedAsTestsOnly()
    {
        using CliSandbox sandbox = new();
        sandbox.WriteSites(Sites(_server.BaseAddress));

        (int exitCode, string output, string error) = sandbox.Run("login", "lab", "--headless");

        Assert.Equal(2, exitCode);
        Assert.Contains("--headless is for tests only", output + error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(sandbox.StateOf("lab"), "storage-state.json")));
    }

    [Fact]
    public void Login_SiteNameWithAnEscapeCharacter_IsRefusedWithoutEchoingIt()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error) = sandbox.Run("login", "a\u001b[31m", "--check");

        Assert.Equal(2, exitCode);
        Assert.Contains("bad site name", output + error, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', output + error);
    }

    // The sites.json of the lab: the login URL signs in by itself, the probe is #signed-in.
    private static string Sites(Uri baseAddress) => Sites(baseAddress, "/__login/home", "#signed-in");

    // The sites.json of the lab with another probe page and element.
    private static string Sites(Uri baseAddress, string probe, string selector)
    {
        return "{ \"sites\": { \"lab\": { \"baseUrl\": \"" + baseAddress.AbsoluteUri +
            "\", \"loginUrl\": \"/__login/auto\", \"loginProbe\": { \"url\": \"" + probe + "\", \"selector\": \"" + selector + "\" } } } }";
    }

    // The origin of an address: scheme, host and port.
    private static string Origin(Uri address) => address.GetLeftPart(UriPartial.Authority);

    // The values of the cookies in a storage state file.
    private static string[] CookieValues(string file)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file));
        List<string> values = [];
        foreach (JsonElement cookie in document.RootElement.GetProperty("cookies").EnumerateArray())
        {
            string value = cookie.GetProperty("value").GetString() ?? string.Empty;
            if (value.Length > 0)
            {
                values.Add(value);
            }
        }

        return [.. values];
    }

    // A port nothing listens on: it was free a moment ago.
    private static int UnusedPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static void AssertNoStackTrace(string text)
    {
        Assert.DoesNotContain("   at ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled", text, StringComparison.Ordinal);
    }
}
