using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The frame a command addresses: the main frame of the page, or the current frame of the tab.
/// An address in a frame that went (its frame element was removed, or the page loaded a new
/// document: the current frame stays until a command sets another), whose document is on
/// another origin than the page, or whose document the tool cannot read names nothing: no
/// other frame is read in its place. The layer of the site reads the main frame only.
/// </summary>
internal static class FrameScope
{
    /// <summary>
    /// The head of the answer of an address in a frame that went: the reason table classes it as
    /// a grounding miss.
    /// </summary>
    internal const string GoneHead = "frame gone: ";

    /// <summary>
    /// The head of the answer of an address in a frame whose document is on another origin than
    /// the page.
    /// </summary>
    internal const string CrossHead = "frame cross-origin: ";

    /// <summary>
    /// The head of the answer of an address in a frame whose document the tool cannot read: an
    /// empty document, or one of the frame element's own text, followed by a fragment or a query.
    /// </summary>
    internal const string UnreadableHead = "frame unreadable: ";

    /// <summary>
    /// The words the frames command puts after its count when the current frame of the tab went.
    /// </summary>
    internal const string CurrentGone = "current frame gone";

    // The documents of a frame that take the origin of the document that made them: exactly
    // these, never one followed by a fragment or a query.
    private const string Blank = "about:blank";
    private const string Srcdoc = "about:srcdoc";

    // What follows one of those documents in the URL of one the tool cannot read.
    private const string Fragment = "#";
    private const string Query = "?";

    // The scheme of a URL of a blob: the origin of the document that made it follows it.
    private const string BlobScheme = "blob:";

    /// <summary>
    /// A copy of a list of frames of the browser, whose events change the list meanwhile: a copy
    /// that the change broke is read and made again. A place the change left empty is left out.
    /// </summary>
    /// <param name="frames">The read of the live list.</param>
    /// <returns>The copy.</returns>
    internal static IFrame[] Copy(Func<IReadOnlyList<IFrame>> frames)
    {
        while (true)
        {
            try
            {
                return [.. frames().Where(frame => frame is not null)];
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                // The list changed while it was copied: it is copied again.
            }
        }
    }

    /// <summary>
    /// Tells whether the frame is the main frame of its page.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>True for the main frame.</returns>
    internal static bool IsTop(IFrame frame) => frame.ParentFrame is null;

    /// <summary>
    /// The layer of the site for a command in a frame: the layer reads the main frame of the page
    /// only, so a command in another frame has no layer.
    /// </summary>
    /// <param name="frame">The frame of the command.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <returns>The layer, or null.</returns>
    internal static ISiteLayer? Layer(IFrame frame, ISiteLayer? layer) => IsTop(frame) ? layer : null;

    /// <summary>
    /// The answer of an address in a frame that may not be read: a frame that went (exit 1), one
    /// whose document is on another origin than the page now (exit 3), or one whose document the
    /// tool cannot read (exit 3). Null for the main frame and for a frame that may be read.
    /// </summary>
    /// <param name="frame">The frame of the command.</param>
    /// <param name="what">The address, or the name of the command.</param>
    /// <returns>The answer of the caller; null when the frame may be read.</returns>
    internal static Answer? Refusal(IFrame frame, string what)
    {
        if (IsTop(frame))
        {
            return null;
        }

        if (frame.IsDetached)
        {
            return new Answer(GoneHead + what, ExitCode.CheckFalse);
        }

        return Access(frame) switch
        {
            FrameAccess.Readable => null,
            FrameAccess.Unreadable => new Answer(UnreadableHead + what, ExitCode.Unavailable),
            _ => new Answer(CrossHead + what, ExitCode.Unavailable),
        };
    }

    /// <summary>
    /// Tells whether a frame a command addressed went while the page of the session is open: the
    /// failure of a command in it is the frame's, never the site's.
    /// </summary>
    /// <param name="frame">The frame the command addressed.</param>
    /// <param name="session">The session of the command.</param>
    /// <returns>True when the frame went.</returns>
    internal static bool Gone(IFrame frame, HostSession session) =>
        !IsTop(frame) && frame.IsDetached && session.Page is { IsClosed: false };

    /// <summary>
    /// Tells whether the document of a frame is on the origin of the document of its page, as
    /// <see cref="Access"/> reads it.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>True when both are on one origin.</returns>
    internal static bool SameOrigin(IFrame frame) => Access(frame) is FrameAccess.Readable;

    /// <summary>
    /// Tells whether the tool may read the document of a frame. The main frame may be read; any
    /// other frame only when it and every frame that holds it up to the main frame are on the
    /// origin of the document of the page. An empty document (no URL, or exactly
    /// <c>about:blank</c>) and a document of the frame element's own text (exactly
    /// <c>about:srcdoc</c>) take the origin of the frame that holds them. Either one followed by
    /// a fragment or a query cannot be read: the driver gets no script context for such a
    /// document, and a read in it would never end; its origin is not claimed either. A blob is on
    /// the origin its URL names after <c>blob:</c>. A URL that does not parse, and a blob whose
    /// origin is opaque, are on no origin of the page. Every frame up to the main frame is
    /// walked: one on another origin makes the frame cross-origin, whatever else the walk meets.
    /// Nothing of the page is evaluated: the URLs of the frames and their parents decide.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>What the tool may do with the document of the frame.</returns>
    internal static FrameAccess Access(IFrame frame)
    {
        Uri? top = null;
        bool unreadable = false;
        for (IFrame current = frame; current.ParentFrame is { } parent; current = parent)
        {
            string url = current.Url;
            if (Inherits(url))
            {
                // The verdict of the frame that holds it: the walk goes on to that one.
                continue;
            }

            if (Unreadable(url))
            {
                // No origin is claimed for it: the walk goes on, and a frame on another origin
                // that holds it still makes the frame cross-origin.
                unreadable = true;
                continue;
            }

            top ??= Uri.TryCreate(frame.Page.MainFrame.Url, UriKind.Absolute, out Uri? main) ? main : null;
            if (top is null || Own(url) is not { } own || !SiteOrigin.Same(own, top))
            {
                return FrameAccess.CrossOrigin;
            }
        }

        return unreadable ? FrameAccess.Unreadable : FrameAccess.Readable;
    }

    // Tells whether a document of a frame takes the origin of the frame that holds it: an empty
    // URL, exactly about:blank and exactly about:srcdoc. Followed by a fragment or a query they
    // do not: the driver gets no script context for such a document, so a read in it would hang
    // the host (see Unreadable).
    private static bool Inherits(string url)
    {
        return url.Length is 0
            || string.Equals(url, Blank, StringComparison.Ordinal)
            || string.Equals(url, Srcdoc, StringComparison.Ordinal);
    }

    // Tells whether a document of a frame is an empty document or one of the frame element's own
    // text followed by a fragment or a query: exactly about:blank or about:srcdoc, then # or ?.
    private static bool Unreadable(string url) => Follows(url, Blank) || Follows(url, Srcdoc);

    // Tells whether a URL is a document followed by a fragment or a query.
    private static bool Follows(string url, string document)
    {
        return url.StartsWith(document + Fragment, StringComparison.Ordinal)
            || url.StartsWith(document + Query, StringComparison.Ordinal);
    }

    // The URL whose origin a document of a frame is on: the URL itself, or for a blob the URL
    // after blob:. Null when it does not parse.
    private static Uri? Own(string url)
    {
        string named = url.StartsWith(BlobScheme, StringComparison.Ordinal) ? url[BlobScheme.Length..] : url;
        return Uri.TryCreate(named, UriKind.Absolute, out Uri? own) ? own : null;
    }
}
