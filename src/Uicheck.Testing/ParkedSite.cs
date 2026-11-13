using System.Collections.Concurrent;
using NUnit.Framework;
using Uicheck.Acuui;
using Uicheck.Core;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Testing;

// The site a parked test runs against: the profile from the file of the sites of the user,
// the layer of the profile and the paths of the state of the site (decision 0002 B4, B11).
// No line of it holds the path of the state directory or of the state of the login.
internal sealed class ParkedSite
{
    // The layers compiled into the library; the profile of the site picks one. A layer keeps
    // the origin of the first profile it sees, so each site gets a layer of its own.
    private static readonly Func<ISiteLayer>[] _layers = [() => new AcuuiLayer()];

    // The layer of each site, by the name, the base URL and the layer of its profile: the
    // caches of a layer live across the tests of the site.
    private static readonly ConcurrentDictionary<(string Site, string BaseUrl, string Layer), ISiteLayer> _siteLayers = new();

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

        SiteProfile profile = Find(name) ?? throw Failed("no site: " + name);
        ISiteLayer? layer = null;
        if (profile.Layer is { } layerName)
        {
            (string, string, string) key = (name, profile.BaseUrl.AbsoluteUri, layerName);
            if (!_siteLayers.TryGetValue(key, out layer))
            {
                layer = NewLayer(layerName) ?? throw Failed("unknown layer: " + layerName);
                layer = _siteLayers.GetOrAdd(key, layer);
            }
        }

        return new ParkedSite(profile, layer, new HostPaths(state, name));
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
