using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The frame a command addresses: the main frame of the page, or the current frame of the tab.
/// An address in a frame that went (its frame element was removed, or the page loaded a new
/// document: the current frame stays until a command sets another), whose document is on
/// another origin than the page or one the page may not reach, or whose document the tool
/// cannot read names nothing: no other frame is read in its place. The layer of the site reads
/// the main frame only.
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

    // Tells, in the realm of the document that holds a frame element, whether that document may
    // reach the document of the frame. The browser gives no document of another origin: a
    // cross-origin one, an empty one that a frame of another origin made, and any document on an
    // opaque origin (a sandbox without allow-same-origin, inherited or sent by the server). An
    // iframe, a frame and an object give their document; an embed gives none, so its frame is
    // found among the frames of the holding window by the element that holds it: a frame of
    // another origin refuses even that question. Any failure is no reach.
    private const string ReachScript = """
        element => {
          try {
            const own = element.contentDocument;
            if (own !== undefined) {
              return own !== null;
            }
            for (let index = 0; index < window.frames.length; index++) {
              try {
                const held = window.frames[index];
                if (held.frameElement === element) {
                  return held.document !== null;
                }
              } catch {
              }
            }
            return false;
          } catch {
            return false;
          }
        }
        """;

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
    /// The answer of an address in a frame that may not be read, as <see cref="AccessAsync"/>
    /// decides it: a frame that went, before or during the check (exit 1), one whose document is
    /// on another origin than the page now, or that the page may not reach (exit 3), or one whose
    /// document the tool cannot read (exit 3). Null for the main frame, at once and without a call
    /// of the browser, and for a frame that may be read. The calls of the check have the bound of
    /// a call into the page: past it the check fails with its timeout, and nothing is read. Any
    /// other failure of the browser while the frame is still there fails the check too.
    /// </summary>
    /// <param name="frame">The frame of the command.</param>
    /// <param name="what">The address, or the name of the command.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the caller; null when the frame may be read.</returns>
    /// <exception cref="TimeoutException">The page did not answer the check in time.</exception>
    internal static async Task<Answer?> RefusalAsync(IFrame frame, string what, CancellationToken cancellationToken)
    {
        if (IsTop(frame))
        {
            return null;
        }

        if (ByUrls(frame, what) is { } refused)
        {
            return refused;
        }

        FrameAccess access;
        try
        {
            access = await AccessAsync(frame, PageCall.Bound, cancellationToken).ConfigureAwait(false);
        }
        catch (PlaywrightException) when (frame.IsDetached)
        {
            return Went(what);
        }

        if (frame.IsDetached)
        {
            return Went(what);
        }

        return Answered(access, what);
    }

    /// <summary>
    /// The answer of an address in a frame that may not be read by the rule of the URLs alone
    /// (<see cref="UrlAccess"/>): a frame that went (exit 1), one whose document is on another
    /// origin than the page now (exit 3), or one whose document the tool cannot read (exit 3).
    /// Null for the main frame and for a frame the URLs let read. This is the rule of the URLs
    /// alone and never enough to read a frame: a URL does not tell an empty document that a
    /// document of another origin made, nor a sandboxed frame. A read asks
    /// <see cref="RefusalAsync"/>, which starts with this rule.
    /// </summary>
    /// <param name="frame">The frame of the command.</param>
    /// <param name="what">The address, or the name of the command.</param>
    /// <returns>The answer of the caller; null when the URLs let read the frame.</returns>
    internal static Answer? UrlRefusal(IFrame frame, string what) => IsTop(frame) ? null : ByUrls(frame, what);

    /// <summary>
    /// Tells whether the tool may read the document of a frame: the rule of the URLs
    /// (<see cref="UrlAccess"/>), and on top of it the check of the browser. The main frame may be
    /// read, without a call. Any other frame the URLs let read is checked link by link from the
    /// main frame down: the frame that holds each link, already found reachable, is asked whether
    /// it may reach the document of the link, by a script in its own realm on the frame element of
    /// the link, never in the document being judged. The browser answers no for a document on
    /// another origin, an empty document that a frame of another origin made (its URL still says
    /// <c>about:blank</c>) and a document on an opaque origin (a sandboxed frame): the frame is
    /// cross-origin then. When every link is reached, the rule of the URLs is read again, as it
    /// stands after the calls. The check never makes readable what the URLs refuse.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <param name="bound">The time the whole check may take.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>What the tool may do with the document of the frame.</returns>
    /// <exception cref="TimeoutException">The page did not answer the check in the bound.</exception>
    /// <exception cref="PlaywrightException">The browser failed the check: the frame, or one that holds it, went or is being replaced.</exception>
    internal static async Task<FrameAccess> AccessAsync(IFrame frame, TimeSpan bound, CancellationToken cancellationToken)
    {
        FrameAccess access = UrlAccess(frame);
        if (access is not FrameAccess.Readable || IsTop(frame))
        {
            return access;
        }

        long start = TimeProvider.System.GetTimestamp();
        List<IFrame> links = [];
        for (IFrame current = frame; current.ParentFrame is { } parent; current = parent)
        {
            links.Add(current);
        }

        // From the main frame down: each script runs in a frame found reachable already.
        for (int index = links.Count - 1; index >= 0; index--)
        {
            if (!await ReachedAsync(links[index], Rest(bound, start), cancellationToken).ConfigureAwait(false))
            {
                return FrameAccess.CrossOrigin;
            }
        }

        return UrlAccess(frame);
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
    /// <see cref="UrlAccess"/> reads it. This is the rule of the URLs alone and never enough to
    /// read a frame: a read asks <see cref="AccessAsync"/>.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>True when the URLs put both on one origin.</returns>
    internal static bool SameOriginByUrl(IFrame frame) => UrlAccess(frame) is FrameAccess.Readable;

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
    /// Nothing of the page is evaluated: the URLs of the frames and their parents decide. This is
    /// the rule of the URLs alone and never enough to read a frame: a URL does not tell an empty
    /// document that a document of another origin made, nor a sandboxed frame, so a read asks
    /// <see cref="AccessAsync"/>.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <returns>What the URLs let the tool do with the document of the frame.</returns>
    internal static FrameAccess UrlAccess(IFrame frame)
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

    // What is left of a bound since a moment; never below zero, so never the infinite bound
    // (minus one millisecond) that would wait without end.
    private static TimeSpan Rest(TimeSpan bound, long since)
    {
        TimeSpan left = bound - TimeProvider.System.GetElapsedTime(since);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    // The answer of an address in a frame that went.
    private static Answer Went(string what) => new(GoneHead + what, ExitCode.CheckFalse);

    // The answer of an address in a frame that is not the main frame, by the rule of the URLs
    // alone; null when the URLs let read it.
    private static Answer? ByUrls(IFrame frame, string what) =>
        frame.IsDetached ? Went(what) : Answered(UrlAccess(frame), what);

    // The answer of an address in a frame that is still there, by what the tool may do with it.
    private static Answer? Answered(FrameAccess access, string what)
    {
        return access switch
        {
            FrameAccess.Readable => null,
            FrameAccess.Unreadable => new Answer(UnreadableHead + what, ExitCode.Unavailable),
            _ => new Answer(CrossHead + what, ExitCode.Unavailable),
        };
    }

    // Tells whether the frame that holds a frame may reach its document, asked in the realm of
    // the holding frame on the frame element, in the time left of the check. The element is let
    // go without a wait.
    private static async Task<bool> ReachedAsync(IFrame frame, TimeSpan left, CancellationToken cancellationToken)
    {
        long start = TimeProvider.System.GetTimestamp();
        IElementHandle element = await PageCall
            .BoundOwnedAsync(frame.FrameElementAsync(), left, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            return await PageCall
                .BoundAsync(element.EvaluateAsync<bool>(ReachScript), Rest(left, start), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            HandOver.Observe(element.DisposeAsync().AsTask());
        }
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
