namespace Uicheck.Core.Browser;

/// <summary>
/// The layer refused the command while it read the page: the table of the markers of the layer
/// does not load (the overlay of the site, or the base of the layer), and every read of the
/// layer that takes the table is refused. The answer is the one line of the refusal, with the
/// file, the reason and the line it is on (exit 2), as a file of the sites that does not load
/// refuses the reads that take it. A layer answers its refusals through the answers it returns
/// where it can; a read that gives no answer back carries them here.
/// </summary>
public sealed class LayerRefusedException : InvalidOperationException
{
    /// <summary>
    /// Starts the refusal of a layer, with the line the command answers.
    /// </summary>
    /// <param name="message">The line of the refusal.</param>
    /// <param name="innerException">The refusal of the layer.</param>
    public LayerRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
