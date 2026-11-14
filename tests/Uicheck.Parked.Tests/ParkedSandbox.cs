using System.Globalization;
using System.Reflection;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Parked.Tests;

// A throw-away config directory and state directory for the tests of the site and of the login state of a
// parked test: the names hold recognisable secrets, and so does the state file, so that a line that leaks
// a path or a cookie is seen.
internal sealed class ParkedSandbox : IDisposable
{
    // A recognisable cookie value: no message of a parked test may hold it.
    public const string CookieSecret = "S3CR3T-COOKIE-VALUE-7f3a9c";

    // A recognisable piece of a directory name: no message of a parked test may hold it.
    public const string DirectorySecret = "dirsecret-5b1e";

    private readonly ParkedEnv _env = new();

    public ParkedSandbox()
    {
        Root = Directory.CreateTempSubdirectory("uct-site-").FullName;
        Config = Path.Combine(Root, "cfg-" + DirectorySecret);
        StateRoot = Path.Combine(Root, "state-" + DirectorySecret);
        State = StateOf("lab");
        _ = Directory.CreateDirectory(Config);
    }

    public string Root { get; }

    public string Config { get; }

    // The root of the state of the sites (UICHECK_STATE_DIR, #32).
    public string StateRoot { get; }

    // The state directory of the site lab: the directory of its name below the root.
    public string State { get; }

    // The state directory of a site below the root.
    public string StateOf(string site) => Path.Combine(StateRoot, SitePaths.SafeName(site));

    public string SitesFile => Path.Combine(Config, "sites.json");

    public string StateFile => Path.Combine(State, "storage-state.json");

    // The state JSON of a login: one cookie with the recognisable value.
    public static string StateJson
    {
        get
        {
            return "{\"cookies\":[{\"name\":\"lab_session\",\"value\":\"" + CookieSecret + "\",\"domain\":\"127.0.0.1\","
                + "\"path\":\"/\",\"expires\":-1,\"httpOnly\":true,\"secure\":false,\"sameSite\":\"Lax\"}],\"origins\":[]}";
        }
    }

    // The sites of the sandbox: a plain one, a second one and one that names a layer that is not there.
    public static string SitesJson(string? extraLayerSite = "lay", string extraLayer = "zzz")
    {
        const string plain = "\"baseUrl\": \"http://127.0.0.1:9\", \"loginProbe\": { \"url\": \"/\", \"selector\": \"#x\" }";
        string layered = extraLayerSite is null
            ? string.Empty
            : ", \"" + extraLayerSite + "\": { " + plain + ", \"layer\": \"" + extraLayer + "\" }";
        return "{ \"sites\": { \"lab\": { " + plain + " }, \"alt\": { " + plain + " }" + layered + " } }";
    }

    // The variables of the process: the config directory and the root of the state of the sites.
    public ParkedEnv Env()
    {
        return _env.Set("UICHECK_CONFIG_DIR", Config).Set("UICHECK_STATE_DIR", StateRoot).Set("UICHECK_SITE", value: null)
            .Set("UICHECK_TRACE_DIR", value: null);
    }

    public async Task WriteSitesAsync(string json) =>
        await File.WriteAllTextAsync(SitesFile, json, TestContext.Current.CancellationToken);

    // The state file of the site: owner-only unless the test asks for another mode.
    public static async Task WriteStateAsync(string directory, UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite)
    {
        _ = Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "storage-state.json");
        await File.WriteAllTextAsync(file, StateJson, TestContext.Current.CancellationToken);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        File.SetUnixFileMode(file, mode);
    }

    public SiteProfile Profile(string site)
    {
        SiteProfilesResult result = SiteProfiles.Load(SitesFile);
        return result.Profiles!.Find(site)!;
    }

    // The names and the sizes of everything under a directory: what a test left there.
    public static string[] Listing(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return
        [
            .. Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(directory, path)
                    + (File.Exists(path) ? ":" + new FileInfo(path).Length.ToString(CultureInfo.InvariantCulture) : "/"))
                .Order(StringComparer.Ordinal),
        ];
    }

    // The files at the top of the temp directory that could be a copy of a login state or of a baseline (the
    // folders of the browser and the files of the build come and go there).
    public static string[] TempFiles()
    {
        string[] marks = ["storage", "state", "cookie", "session", "uct-", "verified", "received", ".json", ".yml", ".png"];
        return
        [
            .. Directory.EnumerateFiles(Path.GetTempPath())
                .Where(file => marks.Any(mark => Path.GetFileName(file).Contains(mark, StringComparison.OrdinalIgnoreCase)))
                .Order(StringComparer.Ordinal),
        ];
    }

    // The value of a property of an object of the Playwright options, by name: this tier names no Playwright
    // symbol.
    public static object? Property(object options, string name) =>
        options.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)!.GetValue(options);

    public void Dispose()
    {
        _env.Dispose();
        if (!Directory.Exists(Root))
        {
            return;
        }

        Directory.Delete(Root, recursive: true);
    }
}
