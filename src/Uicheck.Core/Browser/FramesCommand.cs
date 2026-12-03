using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The frames command: it lists the frames of the page of the current tab below its main frame,
/// never their content, each as <c>depth=1 id=p"x" name=p"x" &lt;url&gt;</c>, for example
/// <c>2 frames: depth=1 id=p"x" name=p"x" &lt;url&gt; current; depth=2 id=- name=- &lt;url&gt;</c>.
/// A frame follows the frame that holds it, one depth further. The id and the name of a frame
/// element are page text, quoted; <c>-</c> when there is none. The frame the commands address is
/// marked <c>current</c>; a current frame that went is in no list, and the head says
/// <c>current frame gone</c> after the count, for example <c>0 frames, current frame gone</c>.
/// A page without frames answers <c>0 frames</c>, exit 0.
/// </summary>
public sealed class FramesCommand : BrowserCommand
{
    // The longest id and name of a frame an answer shows.
    private const int MaxShown = 40;

    /// <summary>
    /// Starts the frames command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public FramesCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "frames";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) =>
        args.Length is 0 ? null : new Answer("frames takes no arguments", ExitCode.Usage);

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session.Browser is not SessionBrowser { Tabs: { Current: { } tab } tabs })
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        IFrame? current = tabs.FrameOf(tab);
        List<string> items = [];
        Listing listing = new(current, session.Context.Options.Profile, items, TimeProvider.System.GetTimestamp());
        await ListAsync(tab.Page.MainFrame, depth: 1, listing, cancellationToken).ConfigureAwait(false);
        string head = string.Create(
            CultureInfo.InvariantCulture,
            $"{items.Count} {(items.Count is 1 ? "frame" : "frames")}");

        // A current frame that went is in no list: the head says so, where it is never cut.
        if (current is { IsDetached: true })
        {
            head += ", " + FrameScope.CurrentGone;
        }

        return session.Writer.Items(Name, head, items);
    }

    // Adds the frames a frame holds, each followed by the frames it holds, one depth further. A
    // frame that goes while it is read is left out, with the frames it held. The frames held are
    // a copy: the events of the browser change the list of the frame meanwhile.
    private static async Task ListAsync(IFrame parent, int depth, Listing listing, CancellationToken cancellationToken)
    {
        IFrame[] children = FrameScope.Copy(() => parent.ChildFrames);
        foreach (IFrame frame in children)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await ItemAsync(frame, depth, listing, cancellationToken).ConfigureAwait(false) is not { } item)
            {
                continue;
            }

            listing.Items.Add(item);
            await ListAsync(frame, depth + 1, listing, cancellationToken).ConfigureAwait(false);
        }
    }

    // One frame as the answer shows it; null when it went. The reads of the browser are bounded
    // by the time an element of an address may take, for the whole list: a busy frame makes
    // the command answer its timeout.
    private static async Task<string?> ItemAsync(IFrame frame, int depth, Listing listing, CancellationToken cancellationToken)
    {
        if (frame.IsDetached)
        {
            return null;
        }

        IFrame? current = listing.Current;
        SiteProfile? profile = listing.Profile;
        string? id;
        try
        {
            IElementHandle element = await FrameCommand.BoundAsync(frame.FrameElementAsync(), listing.Start, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                id = await FrameCommand.BoundAsync(element.GetAttributeAsync("id"), listing.Start, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                await FrameCommand.LetGoAsync(element, listing.Start).ConfigureAwait(false);
            }
        }
        catch (PlaywrightException) when (frame.IsDetached)
        {
            return null;
        }

        string item = string.Create(CultureInfo.InvariantCulture, $"depth={depth}")
            + " id=" + Shown(id)
            + " name=" + Shown(frame.Name)
            + " " + TabAnswers.Shown(frame.Url, profile);
        return ReferenceEquals(frame, current) ? item + " current" : item;
    }

    // An id or a name of a frame element as the answer shows it: page text, quoted; - for none.
    private static string Shown(string? text) => string.IsNullOrEmpty(text) ? "-" : PageText.Quote(text, MaxShown);

    // What a listing carries through the frames: the current frame, the profile of the site, the
    // items so far and the time it started.
    private sealed record Listing(IFrame? Current, SiteProfile? Profile, List<string> Items, long Start);
}
