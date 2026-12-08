using Uicheck.Core;

namespace Uicheck.Browser.Tests;

// How the profile of a lab differs from the plain one: another host name for the loopback
// address of the fixture, a base URL below the root, the layer the host is given, or the
// name of the site itself.
internal sealed record LabSite(string? Host = null, string? BasePath = null, ISiteLayer? Layer = null, string Name = "lab")
{
    // The base URL of the profile on the address of the fixture.
    public Uri BaseAddress(Uri fixture)
    {
        Uri address = Host is { } host ? new UriBuilder(fixture) { Host = host }.Uri : fixture;
        return BasePath is { } path ? new Uri(address, path) : address;
    }
}
