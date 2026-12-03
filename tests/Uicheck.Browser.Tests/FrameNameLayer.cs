using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Browser.Tests;

// A layer with three frame names of the frames lab: "main" (the frame element named xn), "deep" (the frame element named
// deep, inside another frame) and "hidden" (the frame element named hidden, inside a frame of another origin). Any other
// name is not one of the layer. It owns no address and no open.
internal sealed class FrameNameLayer : ISiteLayer
{
    private readonly Lock _gate = new();
    private readonly List<string> _asked = [];

    // The names the frame command asked for, in order.
    public string[] Asked
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    public string Name => "frame-names";

    public bool ForSite(SiteProfile profile) => true;

    public Task<AddressResolution?> ResolveAsync(IPage page, string command, string text, CancellationToken cancellationToken) =>
        Task.FromResult<AddressResolution?>(null);

    public Uri? OpenUrl(SiteProfile profile, string text) => null;

    public Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);

    public string? FrameSelector(string name)
    {
        lock (_gate)
        {
            _asked.Add(name);
        }

        return name switch
        {
            "main" => "iframe[name=\"xn\"]",
            "deep" => "iframe[name=\"deep\"]",
            "hidden" => "iframe[name=\"hidden\"]",
            _ => null,
        };
    }
}
