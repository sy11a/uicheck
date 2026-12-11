using System.Globalization;
using System.Text.Json;

namespace Uicheck.Core.Sites;

// The reader of the file of the sites: the file of the user with the
// profiles of the sites. The file is strict: a property that the tool does not know is an
// error, so that a name that is wrong does not pass unnoticed. The line of an error never
// carries the content of the file: it carries the name of the property and the line it is
// on.
internal ref struct SiteProfileReader
{
    // The name of the property that holds the sites.
    private const string SitesProperty = "sites";

    // The name of the property that holds the base URL of a site.
    private const string BaseUrlProperty = "baseUrl";

    // The name of the property that holds the layer of a site.
    private const string LayerProperty = "layer";

    // The name of the property that holds the browser channel of a site.
    private const string ChannelProperty = "channel";

    // The name of the property that holds the URL of the login of a site.
    private const string LoginUrlProperty = "loginUrl";

    // The name of the property that holds the probe of the login of a site.
    private const string LoginProbeProperty = "loginProbe";

    // The name of the property that holds the idle timeout of a site.
    private const string IdleMinutesProperty = "idleMinutes";

    // The name of the property that holds the build of a site.
    private const string BuildProperty = "build";

    // The name of the property that holds the directory where the tests of a site are parked.
    private const string ParkDirProperty = "parkDir";

    // The name of the property that turns on the asks of a plan run of a site.
    private const string AskProperty = "ask";

    // The name of the property that says whether the screens of a site live in a shell page.
    private const string OpenShellProperty = "openShell";

    // The longest path of the directory of the park that the reader takes.
    private const int MaxParkDirLength = 1024;

    // The name of the property that holds the marker of the build in the page.
    private const string PageProperty = "page";

    // The name of the property that holds the URL of the build on the server.
    private const string ServerProperty = "server";

    // The name of the property that holds the path of the build in the JSON of the server.
    private const string ServerJsonProperty = "serverJson";

    // The name of the property that holds the glob of the bundle of the site.
    private const string BundleProperty = "bundle";

    // The name of the property that holds the URL of the probe of the login.
    private const string UrlProperty = "url";

    // The name of the property that holds the selector of the probe of the login.
    private const string SelectorProperty = "selector";

    // The bytes of the file: the file itself, without the mark of the byte order.
    private readonly byte[] _bytes;

    // The reader of the JSON of the file.
    private Utf8JsonReader _reader;

    // The reason of the failure of the reader, or null when there is none.
    private string? _reason;

    // The place in the file where the failure happened.
    private long _offset;

    // The place in the file of the last token that was read.
    private long _lastOffset;

    // Starts the reader of the file of the sites.
    internal SiteProfileReader(byte[] bytes)
    {
        _bytes = bytes;
        _reader = new Utf8JsonReader(
            bytes,
            new JsonReaderOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
        _reason = null;
        _offset = 0;
        _lastOffset = 0;
    }

    // The profiles of the file of the sites.
    internal static SiteProfilesResult Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        string name = Path.GetFileName(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return SiteProfilesResult.Failed(name + ": the file could not be read");
        }

        SiteProfileReader reader = new(WithoutMark(bytes));
        try
        {
            return reader.ReadFile(name);
        }
        catch (JsonException)
        {
            // The file is not JSON at all: the line of the last token that was read is
            // the line where the file went wrong.
            return SiteProfilesResult.Failed(
                string.Create(CultureInfo.InvariantCulture, $"{name}: the file is not valid JSON (line {reader.LastLine()})"));
        }
    }

    // The file of the sites without the mark of the byte order: that mark is not JSON.
    private static byte[] WithoutMark(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] is 0xEF && bytes[1] is 0xBB && bytes[2] is 0xBF)
        {
            return bytes[3..];
        }

        return bytes;
    }

    // The profiles of the file: the sites and the profile of each of them.
    private SiteProfilesResult ReadFile(string name)
    {
        if (!Next())
        {
            return Failed(name, "the file is empty", 0);
        }

        if (_reader.TokenType is not JsonTokenType.StartObject)
        {
            return Failed(name, "the file must hold an object", _reader.TokenStartIndex);
        }

        Dictionary<string, SiteProfile>? sites = null;
        while (Next())
        {
            if (_reader.TokenType is JsonTokenType.EndObject)
            {
                break;
            }

            if (_reader.TokenType is not JsonTokenType.PropertyName)
            {
                return Failed(name, "the file holds a token that is not a property", _reader.TokenStartIndex);
            }

            string property = _reader.GetString() ?? string.Empty;
            long offset = _reader.TokenStartIndex;
            if (property != SitesProperty)
            {
                return Failed(name, UnknownProperty(property), offset);
            }

            if (!Next())
            {
                return Failed(name, "the file ends in the middle of a property", offset);
            }

            sites = ReadSites();
            if (sites is null || HasFailed)
            {
                return Failed(name);
            }
        }

        if (sites is null)
        {
            return Failed(name, "the file has no sites", 0);
        }

        if (HasFailed)
        {
            return Failed(name);
        }

        return SiteProfilesResult.Loaded(new SiteProfiles(sites));
    }

    // The sites of the file: the name of each site and its profile.
    private Dictionary<string, SiteProfile>? ReadSites()
    {
        if (_reader.TokenType is not JsonTokenType.StartObject)
        {
            Fail("the sites must be an object");
            return null;
        }

        Dictionary<string, SiteProfile> sites = [with(StringComparer.Ordinal)];
        while (Next())
        {
            if (_reader.TokenType is JsonTokenType.EndObject)
            {
                return sites;
            }

            if (_reader.TokenType is not JsonTokenType.PropertyName)
            {
                Fail("the sites hold a token that is not a name");
                return null;
            }

            string site = _reader.GetString() ?? string.Empty;
            if (!SiteName.IsValid(site))
            {
                // The name of the site is the content of the file: the line does not
                // carry it.
                Fail("the name of a site is not valid");
                return null;
            }

            if (!Next())
            {
                Fail("the file ends in the middle of a site");
                return null;
            }

            SiteProfile? profile = ReadProfile(site);
            if (profile is null || HasFailed)
            {
                return null;
            }

            if (!sites.TryAdd(site, profile))
            {
                Fail("the name of a site is not unique");
                return null;
            }
        }

        Fail("the file ends in the middle of the sites");
        return null;
    }

    // The profile of one site: the properties of it, one by one.
    private SiteProfile? ReadProfile(string name)
    {
        if (_reader.TokenType is not JsonTokenType.StartObject)
        {
            Fail("a site must be an object");
            return null;
        }

        SiteValues values = new();
        while (Next())
        {
            if (_reader.TokenType is JsonTokenType.EndObject)
            {
                break;
            }

            if (_reader.TokenType is not JsonTokenType.PropertyName)
            {
                Fail("a site holds a token that is not a property");
                return null;
            }

            string property = _reader.GetString() ?? string.Empty;
            if (!Next())
            {
                Fail("the file ends in the middle of a property");
                return null;
            }

            if (!ReadProperty(property, ref values))
            {
                return null;
            }
        }

        return BuildProfile(name, values);
    }

    // The value of one property of a site. A value that the reader refused stops the
    // load: the first failure is the one that counts.
    private bool ReadProperty(string property, ref SiteValues values)
    {
        if (property == BaseUrlProperty)
        {
            values.BaseUrl = ReadText();
        }
        else if (property == LayerProperty)
        {
            values.Layer = ReadText();
        }
        else if (property == ChannelProperty)
        {
            values.Channel = ReadText();
        }
        else if (property == LoginUrlProperty)
        {
            values.LoginUrl = ReadText();
        }
        else if (property == LoginProbeProperty)
        {
            values.Probe = ReadProbe();
        }
        else if (property == IdleMinutesProperty)
        {
            values.IdleMinutes = ReadNumber();
        }
        else if (property == BuildProperty)
        {
            values.Build = ReadBuild();
        }
        else if (property == ParkDirProperty)
        {
            values.ParkDir = ReadParkDir();
        }
        else if (property == AskProperty)
        {
            values.Ask = ReadFlag();
        }
        else if (property == OpenShellProperty)
        {
            values.OpenShell = ReadFlag();
        }
        else
        {
            Fail(UnknownProperty(property));
        }

        return !HasFailed;
    }

    // The build of a site: the marker of the page, the URL of the server, the path in the
    // JSON of the server and the glob of the bundle. Every one of them is optional.
    private BuildValues? ReadBuild()
    {
        if (_reader.TokenType is not JsonTokenType.StartObject)
        {
            Fail("build must be an object");
            return null;
        }

        BuildValues values = new();
        while (Next())
        {
            if (_reader.TokenType is JsonTokenType.EndObject)
            {
                return values;
            }

            if (_reader.TokenType is not JsonTokenType.PropertyName)
            {
                Fail("build holds a token that is not a property");
                return null;
            }

            string property = _reader.GetString() ?? string.Empty;
            if (!Next())
            {
                Fail("the file ends in the middle of a property");
                return null;
            }

            if (!ReadBuildProperty(property, ref values))
            {
                return null;
            }
        }

        Fail("the file ends in the middle of the build");
        return null;
    }

    // The value of one property of the build: a value that the reader refused stops the
    // load.
    private bool ReadBuildProperty(string property, ref BuildValues values)
    {
        if (property == PageProperty)
        {
            values.Page = ReadText();
        }
        else if (property == ServerProperty)
        {
            values.Server = ReadText();
        }
        else if (property == ServerJsonProperty)
        {
            values.ServerJson = ReadText();
        }
        else if (property == BundleProperty)
        {
            values.Bundle = ReadText();
        }
        else
        {
            Fail(UnknownProperty(property));
        }

        return !HasFailed;
    }

    // The probe of the login of a site: the page and the element of it.
    private (string Url, string Selector)? ReadProbe()
    {
        if (_reader.TokenType is not JsonTokenType.StartObject)
        {
            Fail("loginProbe must be an object");
            return null;
        }

        string? url = null;
        string? selector = null;
        while (Next())
        {
            if (_reader.TokenType is JsonTokenType.EndObject)
            {
                break;
            }

            if (_reader.TokenType is not JsonTokenType.PropertyName)
            {
                Fail("loginProbe holds a token that is not a property");
                return null;
            }

            string property = _reader.GetString() ?? string.Empty;
            if (!Next())
            {
                Fail("the file ends in the middle of a property");
                return null;
            }

            if (!ReadProbeProperty(property, ref url, ref selector))
            {
                return null;
            }
        }

        if (url is null)
        {
            Fail("loginProbe.url is required");
            return null;
        }

        if (string.IsNullOrWhiteSpace(selector))
        {
            Fail("loginProbe.selector is required");
            return null;
        }

        return (url, selector);
    }

    // The value of one property of the probe: the page of the login or the element of
    // it. A value that the reader refused stops the load.
    private bool ReadProbeProperty(string property, ref string? url, ref string? selector)
    {
        if (property == UrlProperty)
        {
            url = ReadText();
        }
        else if (property == SelectorProperty)
        {
            selector = ReadText();
        }
        else
        {
            Fail(UnknownProperty(property));
        }

        return !HasFailed;
    }

    // The line of an unknown property: the name of the property only when it is a
    // plain name, so that no control character of the file reaches the console.
    private static string UnknownProperty(string property) =>
        SiteName.IsPlain(property) ? "unknown property '" + property + "'" : "unknown property";

    // The value of a property, when it is a text: null when the value is null.
    private string? ReadText()
    {
        if (_reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        if (_reader.TokenType is JsonTokenType.String)
        {
            return _reader.GetString();
        }

        Fail("the value must be a text");
        return null;
    }

    // The directory of the park of a site: a rooted path without control characters, and
    // not longer than the reader takes. The failure is on the line of the value; the line
    // does not carry the path. Whether the directory exists is the guard of the park's
    // look, not the reader's.
    private string? ReadParkDir()
    {
        string? text = ReadText();
        if (text is null || HasFailed)
        {
            return null;
        }

        if (!IsParkDir(text))
        {
            Fail("parkDir must be a rooted path without control characters, at most 1024 characters");
            return null;
        }

        return text;
    }

    // Tells whether the text may be the directory of the park: rooted, without control
    // characters, and not too long.
    private static bool IsParkDir(string text)
    {
        if (text.Length is 0 or > MaxParkDirLength)
        {
            return false;
        }

        if (text.Any(character => char.IsControl(character)))
        {
            return false;
        }

        // Two separators at the start make a network share or a device path on Windows
        // (UNC, \\?\): a parked test does not land there.
        if (text.Length >= 2 && text[0] is '\\' or '/' && text[1] is '\\' or '/')
        {
            return false;
        }

        // A path like "C:x" or "\x" is rooted on Windows, yet it depends on the current
        // drive or directory: only a whole path is taken.
        return Path.IsPathFullyQualified(text);
    }

    // The value of a property, when it is true or false: null when the value is null.
    private bool? ReadFlag()
    {
        if (_reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        if (_reader.TokenType is JsonTokenType.True or JsonTokenType.False)
        {
            return _reader.TokenType is JsonTokenType.True;
        }

        Fail("the value must be true or false");
        return null;
    }

    // The value of a property, when it is a whole number: null when the value is null.
    private int? ReadNumber()
    {
        if (_reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        if (_reader.TokenType is JsonTokenType.Number && _reader.TryGetInt32(out int value))
        {
            return value;
        }

        Fail("the value must be a whole number");
        return null;
    }

    // The profile of a site out of the values of its properties.
    private SiteProfile? BuildProfile(string name, SiteValues values)
    {
        if (values.BaseUrl is null)
        {
            Fail("baseUrl is required");
            return null;
        }

        if (!Uri.TryCreate(values.BaseUrl, UriKind.Absolute, out Uri? baseUrl) || !IsHttp(baseUrl))
        {
            Fail("baseUrl must be an absolute http or https URL");
            return null;
        }

        if (baseUrl.UserInfo.Length > 0)
        {
            // The credentials of a URL are tokens: a profile never holds them.
            Fail("baseUrl must not hold a user or a password");
            return null;
        }

        if (values.Layer is { } layer && !SiteName.IsPlain(layer))
        {
            Fail("layer must be the name of a layer");
            return null;
        }

        if (values.Channel is { } channel && !SiteName.IsPlain(channel))
        {
            Fail("channel must be the name of a browser");
            return null;
        }

        if (values.IdleMinutes is { } minutes && (minutes < 1 || minutes > 1440))
        {
            Fail("idleMinutes must be between 1 and 1440");
            return null;
        }

        if (values.Probe is not { } probe)
        {
            Fail("loginProbe is required");
            return null;
        }

        return Assemble(name, values, baseUrl, probe);
    }

    // The profile of a site out of the values of its properties.
    private SiteProfile? Assemble(
        string name,
        SiteValues values,
        Uri baseUrl,
        (string Url, string Selector) probe)
    {
        Uri? loginUrl = null;
        if (values.LoginUrl is { } login)
        {
            loginUrl = SiteUrl(login, baseUrl, "loginUrl");
            if (loginUrl is null)
            {
                return null;
            }
        }

        Uri? probeUrl = SiteUrl(probe.Url, baseUrl, "loginProbe.url");
        if (probeUrl is null)
        {
            return null;
        }

        SiteBuild? build = null;
        if (values.Build is { } buildValues)
        {
            build = ReadBuild(buildValues, baseUrl);
            if (build is null)
            {
                return null;
            }
        }

        return new SiteProfile
        {
            Name = name,
            BaseUrl = baseUrl,
            Layer = values.Layer,
            Channel = values.Channel,
            LoginUrl = loginUrl,
            LoginProbe = new SiteLoginProbe { Url = probeUrl, Selector = probe.Selector },
            IdleMinutes = values.IdleMinutes,
            Build = build,
            ParkDir = values.ParkDir,
            Ask = values.Ask ?? false,
            OpenShell = values.OpenShell ?? false,
        };
    }

    // The build of a site out of the values of its properties: the marker of the page is
    // a JS expression or a meta tag, and the URL of the server stays on the origin of
    // the site.
    private SiteBuild? ReadBuild(BuildValues values, Uri baseUrl)
    {
        if (values.Page is { } page && !IsMarker(page))
        {
            Fail("build.page must start with js: or meta:");
            return null;
        }

        Uri? server = null;
        if (values.Server is { } serverText)
        {
            server = SiteUrl(serverText, baseUrl, "build.server");
            if (server is null)
            {
                return null;
            }
        }

        return new SiteBuild
        {
            Page = values.Page,
            Server = server,
            ServerJson = values.ServerJson,
            Bundle = values.Bundle,
        };
    }

    // Tells whether the marker of the build is a JS expression or a meta tag.
    private static bool IsMarker(string page)
    {
        return page.StartsWith("js:", StringComparison.Ordinal)
            || page.StartsWith("meta:", StringComparison.Ordinal);
    }

    // The URL of the site or of one of its pages: a relative URL belongs to the base of
    // the site. The text is absolute only when it carries a scheme: on Unix a path like
    // "/" passes for the URL of a file, and it is a page of the site. The page of the
    // login stays on the origin of the site: another host, another port or another
    // scheme is refused.
    private Uri? SiteUrl(string text, Uri baseUrl, string property)
    {
        if (IsOtherHost(text))
        {
            // A path that starts with two slashes (or with a backslash) names the
            // authority of another site.
            Fail(property + " must be on the site's origin");
            return null;
        }

        if (text.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? absolute) || !IsHttp(absolute))
            {
                Fail(property + " must be an http or https URL");
                return null;
            }

            if (absolute.UserInfo.Length > 0)
            {
                // The credentials of a URL are tokens: a profile never holds them.
                Fail(property + " must not hold a user or a password");
                return null;
            }

            if (!IsOnOrigin(absolute, baseUrl))
            {
                Fail(property + " must be on the site's origin");
                return null;
            }

            return absolute;
        }

        if (Uri.TryCreate(baseUrl, text, out Uri? relative) && IsHttp(relative))
        {
            if (relative.UserInfo.Length > 0)
            {
                Fail(property + " must not hold a user or a password");
                return null;
            }

            if (!IsOnOrigin(relative, baseUrl))
            {
                Fail(property + " must be on the site's origin");
                return null;
            }

            return relative;
        }

        Fail(property + " is not a URL");
        return null;
    }

    // Tells whether the text names the authority of another site: it starts with two
    // slashes, or with a slash and a backslash.
    private static bool IsOtherHost(string text)
    {
        if (text.Length < 2)
        {
            return false;
        }

        char first = text[0];
        char second = text[1];
        bool firstSlash = first is '/' or '\\';
        bool secondSlash = second is '/' or '\\';
        return firstSlash && secondSlash;
    }

    // Tells whether the URL is on the origin of the site: the same scheme, the same
    // host and the same port.
    private static bool IsOnOrigin(Uri uri, Uri baseUrl) => SiteOrigin.Same(uri, baseUrl);

    // Tells whether the URL is an http or https URL.
    private static bool IsHttp(Uri uri)
    {
        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) ||
            string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal);
    }

    // The next token of the file: false when the file ends.
    private bool Next()
    {
        if (!_reader.Read())
        {
            return false;
        }

        _lastOffset = _reader.TokenStartIndex;
        return true;
    }

    // Tells whether the reader already failed: the first failure is the one that counts,
    // and no load goes on after it.
    private readonly bool HasFailed => _reason is not null;

    // Remembers the failure of the reader: the first one is the one that counts.
    private void Fail(string reason) =>
        Fail(reason, _reader.TokenStartIndex);

    private void Fail(string reason, long offset)
    {
        if (_reason is not null)
        {
            return;
        }

        _reason = reason;
        _offset = offset;
    }

    // The answer of a failure: the line the caller prints.
    private readonly SiteProfilesResult Failed(string name) =>
        SiteProfilesResult.Failed(Line(name, _reason ?? "the file did not load", Line()));

    private readonly SiteProfilesResult Failed(string name, string reason, long offset) =>
        SiteProfilesResult.Failed(Line(name, reason, LineOf(offset)));

    // The line of the file where the failure happened.
    private readonly int Line() => LineOf(_offset);

    // The line of the file where the last token that was read is.
    private readonly int LastLine() => LineOf(_lastOffset);

    // The line of the file where the place is.
    private readonly int LineOf(long offset)
    {
        int line = 1;
        int limit = (int)Math.Min(Math.Max(offset, 0), _bytes.Length);
        for (int index = 0; index < limit; index++)
        {
            if (_bytes[index] is (byte)'\n')
            {
                line++;
            }
        }

        return line;
    }

    // The line of a failure: the name of the file, the reason and the line.
    private static string Line(string name, string reason, int line) =>
        string.Create(CultureInfo.InvariantCulture, $"{name}: {reason} (line {line})");

    // The values of the properties of a site, before they are checked.
    private struct SiteValues
    {
        internal string? BaseUrl;
        internal string? Layer;
        internal string? Channel;
        internal string? LoginUrl;
        internal (string Url, string Selector)? Probe;
        internal int? IdleMinutes;
        internal BuildValues? Build;
        internal string? ParkDir;
        internal bool? Ask;
        internal bool? OpenShell;
    }

    // The values of the properties of the build of a site, before they are checked.
    private struct BuildValues
    {
        internal string? Page;
        internal string? Server;
        internal string? ServerJson;
        internal string? Bundle;
    }
}
