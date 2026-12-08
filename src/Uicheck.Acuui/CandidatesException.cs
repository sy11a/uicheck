namespace Uicheck.Acuui;

/// <summary>
/// The refusal of a candidates table: a file that does not load (the message is the one line the
/// command answers, with the name of the file, the reason and the line it is on, as the reader of
/// the sites writes its refusals), or a row the reads of the layer cannot compose (the message
/// names the row and the reason). The reads of the layer let it out, and the layer answers it as
/// its own refusal (exit 2).
/// </summary>
internal sealed class CandidatesException : InvalidOperationException
{
    /// <summary>
    /// Starts the refusal of a candidates table, with the line the command answers.
    /// </summary>
    /// <param name="message">The line.</param>
    public CandidatesException(string message)
        : base(message)
    {
    }
}
