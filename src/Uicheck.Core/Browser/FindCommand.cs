using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The find command: it finds the elements of the page whose name holds a text, and it
/// gives them the references the agent may use. With <c>--within</c> it waits for the text
/// to show: a find that answers nothing the page shows tries again, with the rhythm of the
/// retries of a plan, until its seconds are up.
/// </summary>
public sealed class FindCommand : BrowserCommand
{
    /// <summary>
    /// Starts the find command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public FindCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "find";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        string[] words = Within.WithoutOption(args, out double seconds);
        if (words.Length is 0)
        {
            return new Answer("find needs a text", ExitCode.Usage);
        }

        IFrame? frame = AddressedFrame(session);
        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        // The find addresses the frame of the session with its first word; the option gives
        // the seconds a miss may take to answer, and the clock of the session measures the
        // wait.
        string text = words[0];
        Answer answer = await Within.ReadAsync(
            async () => await TryOnceAsync(session, frame, text, cancellationToken).ConfigureAwait(false),
            TimeSpan.FromSeconds(seconds),
            session.Context.Time,
            cancellationToken)
            .ConfigureAwait(false);
        return answer;
    }

    // One try of the find: the checks of the frame, the wait for the page of the layer, the
    // matches and the labeled fields. The second word of the answer tells whether the
    // answer is a miss that waiting may improve: nothing the page shows, labeled fields
    // included. A refusal of a frame, or a page the layer does not own, never improves.
    private static async Task<(Answer Answer, bool Misses)> TryOnceAsync(
        HostSession session,
        IFrame frame,
        string text,
        CancellationToken cancellationToken)
    {
        // The checks of the frame around the find are sealed: its matches are given only from the
        // document they checked. A try seals its own.
        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return (refused, false);
        }

        // A page of the layer of the site that is still building itself is waited for: a
        // find before it is built finds nothing yet. The layer reads the frame of the command.
        ISiteLayer? layer = session.Context.Options.SiteLayer;
        if (layer is not null
            && await layer.ReadyAsync(frame, cancellationToken).ConfigureAwait(false) is { } notReady)
        {
            // The frame may have gone, or moved to another origin, while the layer waited:
            // the not-ready answer is given only from the document the checks checked.
            return (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } gone
                ? gone
                : notReady, false);
        }

        IReadOnlyList<SnapshotMatch> matches = await SnapshotSearch
            .FindAsync(frame, text)
            .ConfigureAwait(false);

        // Matches read while the frame went, or moved to another origin, are not given and
        // give no references.
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } moved)
        {
            return (moved, false);
        }

        return await AnswerAsync(session, frame, text, seal, matches, layer, cancellationToken)
            .ConfigureAwait(false);
    }

    // The answer of the find: the table of the session holds the references of these matches,
    // and only of them (the table is replaced by every find), and the layer may know fields
    // the page shows whose label it does not tie to them. The answer is given only from the
    // document the checks of the frame checked: a frame that went, or moved to another origin,
    // while the layer read it, is refused. Nothing the page shows is a miss that waiting may
    // improve: its answer is the one the wait gives at its end.
    private static async Task<(Answer Answer, bool Misses)> AnswerAsync(
        HostSession session,
        IFrame frame,
        string text,
        FrameSeal seal,
        IReadOnlyList<SnapshotMatch> matches,
        ISiteLayer? layer,
        CancellationToken cancellationToken)
    {
        SnapshotSearch.Publish(session, matches);

        IReadOnlyList<LabeledMatch> labeled = await SnapshotSearch
            .LabeledAsync(layer, frame, text, cancellationToken)
            .ConfigureAwait(false);
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } left)
        {
            return (left, false);
        }

        if (matches.Count is 0 && labeled.Count is 0)
        {
            // Nothing the page shows: the layer may know where the text is hidden.
            Answer none = await SnapshotSearch.NoMatchAnswerAsync(session, frame, text, cancellationToken).ConfigureAwait(false);
            return await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } gone
                ? (gone, false)
                : (none, true);
        }

        return (SnapshotSearch.FindAnswer(session, text, matches, labeled, ExitCode.Ok), false);
    }
}
