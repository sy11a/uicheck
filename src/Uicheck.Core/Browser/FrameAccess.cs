namespace Uicheck.Core.Browser;

/// <summary>
/// What the tool may do with the document of a frame.
/// </summary>
internal enum FrameAccess
{
    /// <summary>
    /// The document is on the origin of the page, and every frame that holds it too: it may be
    /// read.
    /// </summary>
    Readable,

    /// <summary>
    /// The document, or a frame that holds it, is on another origin than the page, or on none.
    /// </summary>
    CrossOrigin,

    /// <summary>
    /// No frame up to the main frame is on another origin, but the document, or a frame that
    /// holds it, cannot be read: its origin is not claimed.
    /// </summary>
    Unreadable,
}
