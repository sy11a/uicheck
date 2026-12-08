using System.Collections.Concurrent;
using System.Text.Json;
using NUnit.Framework;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Testing;

// The site a parked test runs against: the profile from the file of the sites of the user,
// the layer of the profile and the paths of the state of the site.
// No line of it holds the path of the state directory or of the state of the login.
internal sealed class ParkedSite
{
    // The line of a load of a second site from one state directory: names that differ in
    // case only, on a file system that ignores the case.
    private const string OtherSite = "state directory holds another site";

    // The line of the old layout, where UICHECK_STATE_DIR named the state directory of one
    // site: the state of the login lies right in what is now the root.
    private const string OldLayout =
        "UICHECK_STATE_DIR is now a root: move storage-state.json into UICHECK_STATE_DIR/<site>/";

    // The layers compiled into the library; the profile of the site picks one. A layer serves
    // the origin of the profile it starts with, so each site gets a layer of its own. A layer
    // takes the environment of the process, as the process owner gives it to the paths of the
    // core, so that it reads the config directory of the user too.
    private static readonly Func<ISiteLayer>[] _layers = [() => new AcuuiLayer(TestEnvironment.Instance, TimeProvider.System)];

    // The layer of each site, by the name, the base URL and the layer of its profile: the
    // caches of a layer live across the tests of the site.
    private static readonly ConcurrentDictionary<(string Site, string BaseUrl, string Layer), ISiteLayer> _siteLayers = new();

    // The site each state directory of the process belongs to, by the whole path. The case of
    // the path is ignored: on a file system that ignores it, Foo and foo are one directory.
    private static readonly ConcurrentDictionary<string, string> _claimed = new(StringComparer.OrdinalIgnoreCase);

    private ParkedSite(SiteProfile profile, ISiteLayer? layer, HostPaths paths)
    {
        Profile = profile;
        Layer = layer;
        Paths = paths;
    }

    // The profile of the site.
    internal SiteProfile Profile { get; }

    // The layer of the site; null when the profile names none.
    internal ISiteLayer? Layer { get; }

    // The paths of the state of the site: the state of the login lives there.
    internal HostPaths Paths { get; }

    // Loads the site of that name; a site that cannot be loaded fails the test on one line.
    internal static ParkedSite Load(string name)
    {
        if (!SiteName.IsValid(name))
        {
            throw Failed("no site");
        }

        string? file = SitePaths.SitesFile(TestEnvironment.Instance);
        string? state = SitePaths.StateDirectory(TestEnvironment.Instance, name);
        if (file is null || state is null)
        {
            throw Failed(SitePaths.NoHomeDirectory);
        }

        if (File.Exists(StateDirectoryCheck.OldStorageState(state)))
        {
            // The line holds neither the directory nor the file.
            throw Failed(OldLayout);
        }

        SiteProfile profile = Find(name) ?? throw Failed("no site: " + name);
        HostPaths paths = new(state, name);
        Claim(paths);

        ISiteLayer? layer = null;
        if (profile.Layer is { } layerName)
        {
            (string, string, string) key = (name, profile.BaseUrl.AbsoluteUri, layerName);
            if (!_siteLayers.TryGetValue(key, out layer))
            {
                layer = NewLayer(layerName) ?? throw Failed("unknown layer: " + layerName);

                // The layer gets the profile of its site before the first step.
                if (!layer.ForSite(profile))
                {
                    throw Failed("the layer serves another site");
                }

                layer = _siteLayers.GetOrAdd(key, layer);
            }
        }

        return new ParkedSite(profile, layer, paths);
    }

    // Claims the state directory for the site: every site has a directory of its own below
    // the root, but two names that differ in case only may name one directory, so the login
    // of one site would go into the context of another. The claim stays as a guard: the first
    // site loaded from a directory keeps it for the process.
    private static void Claim(HostPaths paths)
    {
        if (string.Equals(_claimed.GetOrAdd(paths.StateDirectory, paths.Site), paths.Site, StringComparison.Ordinal))
        {
            return;
        }

        // The line holds neither the directory nor a name of a site.
        throw Failed(OtherSite);
    }

    // Tells whether the state of the login belongs to another site: it holds a cookie, and no
    // cookie whose domain matches the host of the base URL. Only cookies[].domain is read; a
    // state that does not parse is left to the path it takes today.
    internal bool IsForAnotherSite(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind is not JsonValueKind.Object
                || !document.RootElement.TryGetProperty("cookies", out JsonElement cookies)
                || cookies.ValueKind is not JsonValueKind.Array
                || cookies.GetArrayLength() is 0)
            {
                return false;
            }

            foreach (JsonElement cookie in cookies.EnumerateArray())
            {
                if (cookie.ValueKind is JsonValueKind.Object
                    && cookie.TryGetProperty("domain", out JsonElement domain)
                    && domain.ValueKind is JsonValueKind.String
                    && MatchesHost(domain.GetString()!))
                {
                    return false;
                }
            }

            return true;
        }
    }

    // Tells whether the domain of a cookie matches the host of the base URL. One trailing dot
    // is dropped from both before comparing, so a com. cannot pass as a suffix of example.com.
    // A domain without a leading dot is a host-only cookie: it matches the host exactly only.
    // A domain with a leading dot is a domain cookie: it matches the host itself or a
    // dot-suffix of it. An IP host and localhost match exactly. A domain of one label (.com)
    // matches the host exactly, never as a suffix: a bare top-level domain would pass a state
    // as this site's for every host under it. A public suffix of more labels (co.uk,
    // github.io) is not detected, as there is no list of the public suffixes here: Chromium
    // refuses to store a cookie for a public suffix, so a state uicheck login wrote cannot
    // hold one.
    private bool MatchesHost(string domain)
    {
        Uri baseUrl = Profile.BaseUrl;
        string host = baseUrl.IdnHost.Trim('[', ']');
        host = host.EndsWith('.') ? host[..^1] : host;
        string cookieDomain = domain.EndsWith('.') ? domain[..^1] : domain;
        bool hostOnly = !cookieDomain.StartsWith('.');
        cookieDomain = hostOnly ? cookieDomain : cookieDomain[1..];
        cookieDomain = cookieDomain.Trim('[', ']');
        if (cookieDomain.Length is 0)
        {
            return false;
        }

        if (string.Equals(host, cookieDomain, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        bool exact = hostOnly
            || baseUrl.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || !cookieDomain.Contains('.', StringComparison.Ordinal);
        return !exact && host.EndsWith("." + cookieDomain, StringComparison.OrdinalIgnoreCase);
    }

    // A new layer of that name; null when no compiled layer has the name.
    private static ISiteLayer? NewLayer(string layerName)
    {
        foreach (Func<ISiteLayer> compiled in _layers)
        {
            ISiteLayer layer = compiled();
            if (string.Equals(layer.Name, layerName, StringComparison.Ordinal))
            {
                return layer;
            }
        }

        return null;
    }

    // Fails the test with the line and gives the exception the caller throws.
    internal static AssertionException Failed(string line)
    {
        Assert.Fail(line);
        return new AssertionException(line);
    }

    // The profile of the site in the file of the sites; null when the file or the site is
    // not there. A file that does not load fails the test with the line of the reader.
    private static SiteProfile? Find(string name)
    {
        SiteProfilesResult result = SitePaths.LoadProfiles(TestEnvironment.Instance);
        if (result.Error is { } error)
        {
            throw Failed(error);
        }

        return result.Profiles?.Find(name);
    }
}
