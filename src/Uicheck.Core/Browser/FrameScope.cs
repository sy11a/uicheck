using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The frame a command addresses: the main frame of the page, or the current frame of the tab.
/// An address in a frame that went (its frame element was removed, or the page loaded a new
/// document: the current frame stays until a command sets another) or whose document is on
/// another origin than the page names nothing: no other frame is read in its place. The layer
/// of the site reads the main frame only.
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
    /// The words the frames command puts after its count when the current frame of the tab went.
    /// </summary>
    internal const string CurrentGone = "current frame gone";

    // The documents of a frame that take the origin of the document that made them.
    private const string Blank = "about:blank";
    private const string Srcdoc = "about:srcdoc";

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
    /// The answer of an address in a frame that may not be read: a frame that went (exit 1), or
    /// one whose document is on another origin than the page now (exit 3). Null for the main
    /// frame and for a frame that may be read.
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

        return SameOrigin(frame) ? null : new Answer(CrossHead + what, ExitCode.Unavailable);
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
    /// Tells whether the document of a frame is on the origin of the document of its page: an
    /// empty document and a document of the frame element's own text take the origin of the
    /// document that made them.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>True when both are on one origin.</returns>
    internal static bool SameOrigin(IFrame frame)
    {
        string url = frame.Url;
        if (string.Equals(url, Blank, StringComparison.Ordinal) || string.Equals(url, Srcdoc, StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(url, UriKind.Absolute, out Uri? own)
            && Uri.TryCreate(frame.Page.MainFrame.Url, UriKind.Absolute, out Uri? top)
            && SiteOrigin.Same(own, top);
    }
}
