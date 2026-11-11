using Uicheck.Core;

[assembly: CLSCompliant(true)]

namespace Uicheck.Acuui;

/// <summary>
/// The layer of the Acumatica Modern UI stand: it adds the screen knowledge to the core
/// (decision 0002 B3).
/// </summary>
public sealed class AcuuiLayer : ISiteLayer
{
    // The name of the layer: the site profile picks it with "layer: acuui".
    public string Name => "acuui";
}
