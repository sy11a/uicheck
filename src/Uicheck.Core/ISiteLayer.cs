[assembly: CLSCompliant(true)]

namespace Uicheck.Core;

/// <summary>
/// A site layer adds commands, an address resolver and cache hints to the core (decision 0002 B3).
/// The layers are compiled into the <c>uicheck</c> executable; the site profile picks one.
/// </summary>
public interface ISiteLayer
{
    // The name of the layer: the one a site profile uses to pick the layer.
    string Name { get; }
}
