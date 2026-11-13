using System.Globalization;
using System.Text;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The file of the sites: the profiles, the strict reading and the error lines that never
// echo what the file holds (decision 0002 B4).
public sealed class SiteProfilesTests : IDisposable
{
    // A value that looks like a secret: no error line may ever carry it.
    private const string Secret = "s3cr3t-TOKEN-9f8e7d";

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Load_ValidFileWithEveryField_GivesTheProfile()
    {
        const string json = """
            {
              "sites": {
                "lab": {
                  "baseUrl": "https://lab.example.com:8443/app/",
                  "layer": "acuui",
                  "channel": "chrome",
                  "loginUrl": "/login",
                  "loginProbe": { "url": "home", "selector": "#user-menu" },
                  "idleMinutes": 30
                }
              }
            }
            """;

        SiteProfilesResult result = Load(json);

        Assert.True(result.IsLoaded, result.Error);
        Assert.Null(result.Error);
        SiteProfile profile = Assert.IsType<SiteProfile>(result.Profiles!.Find("lab"));
        Assert.Equal("lab", profile.Name);
        Assert.Equal(new Uri("https://lab.example.com:8443/app/"), profile.BaseUrl);
        Assert.Equal("acuui", profile.Layer);
        Assert.Equal("chrome", profile.Channel);
        Assert.Equal(new Uri("https://lab.example.com:8443/login"), profile.LoginUrl);
        Assert.Equal(new Uri("https://lab.example.com:8443/app/home"), profile.LoginProbe.Url);
        Assert.Equal("#user-menu", profile.LoginProbe.Selector);
        Assert.Equal(30, profile.IdleMinutes);
    }

    [Fact]
    public void Load_OnlyTheRequiredFields_LeavesTheOthersNull()
    {
        SiteProfilesResult result = Load(Site("""{ "baseUrl": "http://127.0.0.1:5000", "loginProbe": { "url": "/", "selector": "#x" } }"""));

        SiteProfile profile = Assert.IsType<SiteProfile>(result.Profiles!.Find("a"));
        Assert.Null(profile.Layer);
        Assert.Null(profile.Channel);
        Assert.Null(profile.LoginUrl);
        Assert.Null(profile.IdleMinutes);
        Assert.Null(result.Profiles.Find("missing"));
    }

    [Fact]
    public void Load_AbsoluteSameOriginLoginAndProbeUrls_AreKept()
    {
        SiteProfilesResult result = Load(Site(
            """
            {
              "baseUrl": "https://lab.example.com/",
              "loginUrl": "https://lab.example.com/signin",
              "loginProbe": { "url": "https://lab.example.com:443/x", "selector": "#x" }
            }
            """));

        Assert.True(result.IsLoaded, result.Error);
        SiteProfile profile = Assert.IsType<SiteProfile>(result.Profiles!.Find("a"));
        Assert.Equal(new Uri("https://lab.example.com/signin"), profile.LoginUrl);
        Assert.Equal(new Uri("https://lab.example.com/x"), profile.LoginProbe.Url);
    }

    // The text is JSON as written in the file: the backslashes are escaped.
    [Theory]
    [InlineData("//other.host/x")]
    [InlineData("\\\\\\\\other.host\\\\x")]
    [InlineData("https://other.host/x")]
    [InlineData("https://lab.example.com:8443/x")]
    [InlineData("http://lab.example.com/x")]
    public void Load_LoginAndProbeUrlsOutsideTheOrigin_AreRefusedWithTheLine(string text)
    {
        SiteProfilesResult login = Load(Site(
            "{ \"baseUrl\": \"https://lab.example.com/\", \"loginUrl\": \"" + text +
            "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));
        SiteProfilesResult probe = Load(Site(
            "{ \"baseUrl\": \"https://lab.example.com/\",\n \"loginProbe\": { \"url\": \"" + text + "\", \"selector\": \"#x\" } }"));

        Assert.False(login.IsLoaded);
        Assert.Equal("sites.json: loginUrl must be on the site's origin (line 1)", login.Error);
        Assert.False(probe.IsLoaded);
        Assert.Equal("sites.json: loginProbe.url must be on the site's origin (line 2)", probe.Error);
    }

    [Theory]
    [InlineData("https://agent@lab.example/")]
    [InlineData("https://agent:" + Secret + "@lab.example/")]
    [InlineData("https://:" + Secret + "@lab.example/")]
    public void Load_ABaseUrlWithAUserOrAPassword_IsRefusedWithoutEchoingIt(string text)
    {
        SiteProfilesResult result = Load(Site("{ \"baseUrl\": \"" + text + "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));

        Assert.False(result.IsLoaded);
        Assert.Null(result.Profiles);
        Assert.Equal("sites.json: baseUrl must not hold a user or a password (line 1)", result.Error);
        Assert.DoesNotContain(Secret, result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("agent", result.Error, StringComparison.Ordinal);
    }

    // A user or a password in loginUrl, loginProbe.url or build.server, absolute or in a form that only
    // the resolution against the base makes absolute (backslashes after the scheme), is refused before the
    // origin is looked at, and the line names the field, never the user or the password (#34). The text
    // is JSON as written in the file: the backslashes are escaped.
    [Theory]
    [InlineData("loginUrl", "https://agent@lab.example.com/x")]
    [InlineData("loginUrl", "https://agent:" + Secret + "@lab.example.com/x")]
    [InlineData("loginUrl", "https://:" + Secret + "@lab.example.com/x")]
    [InlineData("loginUrl", "https://agent:" + Secret + "@other.example.com/x")]
    [InlineData("loginUrl", "https:\\\\\\\\agent:" + Secret + "@lab.example.com/x")]
    [InlineData("loginUrl", "https:/\\\\agent:" + Secret + "@lab.example.com/x")]
    [InlineData("loginProbe.url", "https://agent@lab.example.com/x")]
    [InlineData("loginProbe.url", "https://agent:" + Secret + "@lab.example.com/x")]
    [InlineData("loginProbe.url", "https://:" + Secret + "@lab.example.com/x")]
    [InlineData("loginProbe.url", "https://agent:" + Secret + "@other.example.com/x")]
    [InlineData("loginProbe.url", "https:\\\\\\\\agent:" + Secret + "@lab.example.com/x")]
    [InlineData("loginProbe.url", "https:/\\\\agent:" + Secret + "@lab.example.com/x")]
    [InlineData("build.server", "https://agent@lab.example.com/x")]
    [InlineData("build.server", "https://agent:" + Secret + "@lab.example.com/x")]
    [InlineData("build.server", "https://:" + Secret + "@lab.example.com/x")]
    [InlineData("build.server", "https://agent:" + Secret + "@other.example.com/x")]
    [InlineData("build.server", "https:\\\\\\\\agent:" + Secret + "@lab.example.com/x")]
    [InlineData("build.server", "https:/\\\\agent:" + Secret + "@lab.example.com/x")]
    public void Load_AUrlOfThePagesWithAUserOrAPassword_IsRefusedWithTheFieldWithoutEchoingIt(string field, string text)
    {
        string login = field is "loginUrl" ? text : "/login";
        string probe = field is "loginProbe.url" ? text : "/";
        string server = field is "build.server" ? text : "/build";

        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"https://lab.example.com/\", \"loginUrl\": \"" + login + "\", \"loginProbe\": { \"url\": \"" + probe +
            "\", \"selector\": \"#x\" }, \"build\": { \"server\": \"" + server + "\" } }"));

        Assert.False(result.IsLoaded);
        Assert.Null(result.Profiles);
        Assert.Equal("sites.json: " + field + " must not hold a user or a password (line 1)", result.Error);
        Assert.DoesNotContain(Secret, result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("agent", result.Error, StringComparison.Ordinal);
    }

    // The same origin written with another host case, an explicit default port, or the other form of an
    // international host: loginUrl, loginProbe.url and build.server are on the origin of the site.
    [Theory]
    [InlineData("https://lab.example.com/", "https://LAB.Example.COM/x")]
    [InlineData("https://lab.example.com/", "https://lab.example.com:443/x")]
    [InlineData("https://lab.example.com:443/", "https://lab.example.com/x")]
    [InlineData("http://lab.example.com/", "http://lab.example.com:80/x")]
    [InlineData("https://bücher.example/", "https://xn--bcher-kva.example/x")]
    [InlineData("https://xn--bcher-kva.example/", "https://bücher.example/x")]
    [InlineData("https://xn--bcher-kva.example/", "https://BÜCHER.example:443/x")]
    public void Load_UrlsOnTheOriginWrittenOtherwise_AreAccepted(string site, string page)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"" + site + "\", \"loginUrl\": \"" + page + "\", \"loginProbe\": { \"url\": \"" + page +
            "\", \"selector\": \"#x\" }, \"build\": { \"server\": \"" + page + "\" } }"));

        Assert.True(result.IsLoaded, result.Error);
        SiteProfile profile = Assert.IsType<SiteProfile>(result.Profiles!.Find("a"));
        Assert.Equal(new Uri(page), profile.LoginUrl);
        Assert.Equal(new Uri(page), profile.LoginProbe.Url);
        Assert.Equal(new Uri(page), profile.Build!.Server);
    }

    [Theory]
    [InlineData("https://lab.example.com:8443/x")]
    [InlineData("http://lab.example.com/x")]
    [InlineData("https://other.example.com/x")]
    [InlineData("https://lab.example.com./x")]
    [InlineData("https://xn--bcher-kva.example/x")]
    public void Load_ABuildServerOutsideTheOrigin_IsRefusedWithTheLine(string text)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"https://lab.example.com/\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" },\n" +
            " \"build\": { \"server\": \"" + text + "\" } }"));

        Assert.False(result.IsLoaded);
        Assert.Equal("sites.json: build.server must be on the site's origin (line 2)", result.Error);
    }

    [Theory]
    [InlineData("https://lab.example.com:8443/x")]
    [InlineData("http://lab.example.com/x")]
    [InlineData("https://other.example.com/x")]
    public void Load_ALoginUrlOfAnotherPortSchemeOrHost_WithAUnicodeBase_IsRefusedWithTheLine(string text)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"https://bücher.example/\", \"loginUrl\": \"" + text.Replace("lab.example.com", "bücher.example", StringComparison.Ordinal) +
            "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));

        Assert.False(result.IsLoaded);
        Assert.Equal("sites.json: loginUrl must be on the site's origin (line 1)", result.Error);
    }

    [Fact]
    public void Load_UnknownPropertyWithAControlCharacterInTheKey_DoesNotEchoTheKey()
    {
        SiteProfilesResult result = Load(
            "{\n  \"sites\": {\n    \"a\": {\n      \"baseUrl\": \"http://x/\",\n      \"bo\\u001b[31mgus\": 1,\n      \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" }\n    }\n  }\n}");

        Assert.False(result.IsLoaded);
        Assert.Equal("sites.json: unknown property (line 5)", result.Error);
        Assert.DoesNotContain('\u001b', result.Error!);
    }

    [Theory]
    [InlineData("/", "http://127.0.0.1:5000/")]
    [InlineData("/home", "http://127.0.0.1:5000/home")]
    [InlineData("/a/b?c=1", "http://127.0.0.1:5000/a/b?c=1")]
    public void Load_SlashRelativeUrls_ResolveAgainstTheBaseUrlAndNeverBecomeFileUrls(string relative, string expected)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"http://127.0.0.1:5000/\", \"loginUrl\": \"" + relative +
            "\", \"loginProbe\": { \"url\": \"" + relative + "\", \"selector\": \"#x\" } }"));

        Assert.True(result.IsLoaded, result.Error);
        SiteProfile profile = Assert.IsType<SiteProfile>(result.Profiles!.Find("a"));
        Assert.Equal(new Uri(expected), profile.LoginUrl);
        Assert.Equal(new Uri(expected), profile.LoginProbe.Url);
    }

    [Fact]
    public void Load_UnknownPropertyOfASite_IsAnErrorWithTheNameAndTheLine()
    {
        const string json = "{\n  \"sites\": {\n    \"a\": {\n      \"baseUrl\": \"http://x/\",\n      \"bogus\": 1,\n      \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" }\n    }\n  }\n}";

        SiteProfilesResult result = Load(json);

        Assert.False(result.IsLoaded);
        Assert.Null(result.Profiles);
        Assert.Equal("sites.json: unknown property 'bogus' (line 5)", result.Error);
    }

    [Fact]
    public void Load_UnknownTopLevelProperty_IsAnErrorWithTheNameAndTheLine()
    {
        SiteProfilesResult result = Load("{\n  \"extra\": true,\n  \"sites\": {}\n}");

        Assert.Equal("sites.json: unknown property 'extra' (line 2)", result.Error);
    }

    [Fact]
    public void Load_UnknownPropertyOfTheProbe_IsAnErrorWithTheNameAndTheLine()
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"http://x/\",\n \"loginProbe\": { \"url\": \"/\",\n \"selectr\": \"#x\" } }"));

        Assert.Equal("sites.json: unknown property 'selectr' (line 3)", result.Error);
    }

    [Fact]
    public void Load_CommentsAndTrailingCommas_AreAccepted()
    {
        const string json = """
            // the sites of the user
            {
              /* one site */
              "sites": {
                "a": {
                  "baseUrl": "http://x/", // trailing comment
                  "loginProbe": { "url": "/", "selector": "#x", },
                  "idleMinutes": 5,
                },
              },
            }
            """;

        SiteProfilesResult result = Load(json);

        Assert.True(result.IsLoaded, result.Error);
        Assert.Equal(5, result.Profiles!.Find("a")!.IdleMinutes);
    }

    [Fact]
    public void Load_ByteOrderMark_IsAccepted()
    {
        string path = Path.Combine(Directory(), "sites.json");
        byte[] body = Encoding.UTF8.GetBytes(Site("""{ "baseUrl": "http://x/", "loginProbe": { "url": "/", "selector": "#x" } }"""));
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. body]);

        Assert.True(SiteProfiles.Load(path).IsLoaded);
    }

    [Fact]
    public void Load_MissingLoginProbe_IsAnError()
    {
        SiteProfilesResult result = Load(Site("""{ "baseUrl": "http://x/" }"""));

        Assert.False(result.IsLoaded);
        AssertLine(result, "loginProbe is required");
    }

    [Theory]
    [InlineData("""{ "baseUrl": "http://x/", "loginProbe": { "selector": "#x" } }""", "loginProbe.url is required")]
    [InlineData("""{ "baseUrl": "http://x/", "loginProbe": { "url": "/" } }""", "loginProbe.selector is required")]
    [InlineData("""{ "baseUrl": "http://x/", "loginProbe": { "url": "/", "selector": "  " } }""", "loginProbe.selector is required")]
    [InlineData("""{ "loginProbe": { "url": "/", "selector": "#x" } }""", "baseUrl is required")]
    public void Load_IncompleteSite_IsAnError(string site, string reason)
    {
        SiteProfilesResult result = Load(Site(site));

        AssertLine(result, reason);
    }

    [Theory]
    [InlineData("ftp://x/")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/relative/only")]
    [InlineData("not a url")]
    public void Load_BaseUrlThatIsNotAbsoluteHttp_IsAnError(string text)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"" + text + "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));

        AssertLine(result, "baseUrl must be an absolute http or https URL");
    }

    [Theory]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://host/x")]
    [InlineData("javascript:alert(1)")]
    public void Load_ProbeUrlThatIsNotHttp_IsRefused(string text)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"http://x/\", \"loginProbe\": { \"url\": \"" + text + "\", \"selector\": \"#x\" } }"));

        Assert.False(result.IsLoaded);
        Assert.StartsWith("sites.json: loginProbe.url ", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_LoginUrlThatIsAFileUrl_IsRefused()
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"http://x/\", \"loginUrl\": \"file:///etc/passwd\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));

        Assert.False(result.IsLoaded);
        Assert.StartsWith("sites.json: loginUrl ", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1441)]
    public void Load_IdleMinutesOutOfRange_IsRefused(int minutes)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"http://x/\", \"idleMinutes\": " + minutes.ToString(CultureInfo.InvariantCulture) +
            ", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));

        AssertLine(result, "idleMinutes must be between 1 and 1440");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1440)]
    public void Load_IdleMinutesAtTheEdges_AreAccepted(int minutes)
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"http://x/\", \"idleMinutes\": " + minutes.ToString(CultureInfo.InvariantCulture) +
            ", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));

        Assert.Equal(minutes, result.Profiles!.Find("a")!.IdleMinutes);
    }

    [Theory]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("-x")]
    [InlineData("")]
    public void Load_InvalidSiteKey_IsRefusedAndTheKeyIsNotEchoed(string key)
    {
        string json = "{ \"sites\": { \"" + key + "\": { \"baseUrl\": \"http://x/\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } } } }";

        SiteProfilesResult result = Load(json);

        Assert.False(result.IsLoaded);
        Assert.Equal("sites.json: the name of a site is not valid (line 1)", result.Error);
    }

    // Every profile has the wrong-typed value on line 3 (Site() puts the profile on line 1).
    [Theory]
    [InlineData("baseUrl", "{\n \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" },\n \"baseUrl\": 5 }", "the value must be a text")]
    [InlineData("layer", "{\n \"baseUrl\": \"http://x/\",\n \"layer\": 5,\n \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }", "the value must be a text")]
    [InlineData("channel", "{\n \"baseUrl\": \"http://x/\",\n \"channel\": true,\n \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }", "the value must be a text")]
    [InlineData("loginUrl", "{\n \"baseUrl\": \"http://x/\",\n \"loginUrl\": [1],\n \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }", "the value must be a text")]
    [InlineData("idleMinutes", "{\n \"baseUrl\": \"http://x/\",\n \"idleMinutes\": \"30\",\n \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }", "the value must be a whole number")]
    [InlineData("idleMinutesFraction", "{\n \"baseUrl\": \"http://x/\",\n \"idleMinutes\": 1.5,\n \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }", "the value must be a whole number")]
    [InlineData("loginProbe", "{\n \"baseUrl\": \"http://x/\",\n \"loginProbe\": \"x\" }", "loginProbe must be an object")]
    [InlineData("loginProbe.url", "{\n \"baseUrl\": \"http://x/\",\n \"loginProbe\": { \"url\": 5, \"selector\": \"#x\" } }", "the value must be a text")]
    [InlineData("loginProbe.selector", "{\n \"baseUrl\": \"http://x/\",\n \"loginProbe\": { \"url\": \"/\", \"selector\": {} } }", "the value must be a text")]
    public void Load_WrongTypedValue_IsFailedWithTheReasonAndTheLine(string label, string profile, string reason)
    {
        Assert.NotNull(label);

        SiteProfilesResult result = Load(Site(profile));

        Assert.False(result.IsLoaded);
        Assert.Null(result.Profiles);
        Assert.Equal("sites.json: " + reason + " (line 3)", result.Error);
    }

    [Fact]
    public void Load_DuplicateSiteName_IsFailedInOneLineWithoutAnException()
    {
        const string profile = "{ \"baseUrl\": \"http://x/\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }";

        SiteProfilesResult result = Load("{ \"sites\": {\n\"a\": " + profile + ",\n\"a\": " + profile + " } }");

        AssertLine(result, "the name of a site is not unique");
        Assert.DoesNotContain('\n', result.Error!);
    }

    [Fact]
    public void Load_NullForTheOptionalValues_Loads()
    {
        SiteProfilesResult result = Load(Site(
            "{ \"baseUrl\": \"http://x/\", \"layer\": null, \"channel\": null, \"loginUrl\": null, \"idleMinutes\": null, " +
            "\"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"));

        Assert.True(result.IsLoaded, result.Error);
        SiteProfile profile = Assert.IsType<SiteProfile>(result.Profiles!.Find("a"));
        Assert.Null(profile.Layer);
        Assert.Null(profile.Channel);
        Assert.Null(profile.LoginUrl);
        Assert.Null(profile.IdleMinutes);
    }

    [Theory]
    [MemberData(nameof(FilesWithASecret))]
    public void Load_ErrorLines_DoNotEchoValuesFromTheFile(string json)
    {
        SiteProfilesResult result = Load(json);

        Assert.False(result.IsLoaded);
        Assert.NotNull(result.Error);
        Assert.DoesNotContain(Secret, result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', result.Error);
        Assert.StartsWith("sites.json: ", result.Error, StringComparison.Ordinal);
    }

    public static TheoryData<string> FilesWithASecret()
    {
        return
        [
        // A value that is not a URL, a wrong scheme, a probe that is not one.
        Site("{ \"baseUrl\": \"" + Secret + "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"),
        Site("{ \"baseUrl\": \"ftp://" + Secret + "/\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"),
        Site("{ \"baseUrl\": \"http://x/\", \"loginUrl\": \"file:///" + Secret + "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"),
        Site("{ \"baseUrl\": \"http://x/\", \"loginProbe\": { \"url\": \"file:///" + Secret + "\", \"selector\": \"#x\" } }"),
        Site("{ \"baseUrl\": \"http://x/\", \"layer\": \"" + Secret + "!\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"),
        Site("{ \"baseUrl\": \"http://x/\", \"channel\": \"" + Secret + "!\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"),
        Site("{ \"baseUrl\": \"http://x/\", \"loginProbe\": \"" + Secret + "\" }"),
        Site("{ \"baseUrl\": \"http://x/\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"" + Secret + "\", \"bogus\": \"" + Secret + "\" } }"),
        // A value of the wrong type.
        Site("{ \"baseUrl\": \"http://x/\", \"idleMinutes\": \"" + Secret + "\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"),
        Site("{ \"baseUrl\": \"http://x/\", \"layer\": { \"" + Secret + "\": 1 }, \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" } }"),
        // A site key that is not a name, a file that is not JSON.
        "{ \"sites\": { \"" + Secret + "/..\": {} } }",
        "{ \"sites\": { \"a\": " + Secret + " } }",
        "{ \"sites\": " + Secret,
        Secret,
        "[\"" + Secret + "\"]",
        ];
    }

    [Fact]
    public void Load_MissingFile_IsAnErrorWithoutThePath()
    {
        SiteProfilesResult result = SiteProfiles.Load(Path.Combine(Directory(), "sites.json"));

        Assert.False(result.IsLoaded);
        Assert.Equal("sites.json: the file could not be read", result.Error);
    }

    [Fact]
    public void Load_EmptyFile_IsAnError()
    {
        SiteProfilesResult result = Load(string.Empty);

        Assert.False(result.IsLoaded);
        Assert.StartsWith("sites.json: ", result.Error, StringComparison.Ordinal);
    }

    // One site named "a" with the JSON of its profile.
    private static string Site(string profile) => "{ \"sites\": { \"a\": " + profile + " } }";

    private static void AssertLine(SiteProfilesResult result, string reason)
    {
        Assert.False(result.IsLoaded);
        Assert.NotNull(result.Error);
        Assert.StartsWith("sites.json: " + reason + " (line ", result.Error, StringComparison.Ordinal);
        Assert.EndsWith(")", result.Error, StringComparison.Ordinal);
    }

    private string Directory()
    {
        _ = System.IO.Directory.CreateDirectory(_temp.Path);
        return _temp.Path;
    }

    private SiteProfilesResult Load(string json)
    {
        string path = Path.Combine(Directory(), "sites.json");
        File.WriteAllText(path, json);
        return SiteProfiles.Load(path);
    }
}
