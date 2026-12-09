using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The find command: it finds the elements of the page whose name holds a text, and it
/// gives them the references the agent may use.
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

        if (args.Length is 0)
        {
            return new Answer("find needs a text", ExitCode.Usage);
        }

        IFrame? frame = AddressedFrame(session);
        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        string text = args[0];

        // The checks of the frame around the find are sealed: its matches are given only from the
        // document they checked.
        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        // A page of the layer of the site that is still building itself is waited for: a
        // find before it is built finds nothing yet. The layer reads the frame of the command.
        ISiteLayer? layer = session.Context.Options.SiteLayer;
        if (layer is not null
            && await layer.ReadyAsync(frame, cancellationToken).ConfigureAwait(false) is { } notReady)
        {
            // The frame may have gone, or moved to another origin, while the layer waited:
            // the not-ready answer is given only from the document the checks checked.
            return await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } gone
                ? gone
                : notReady;
        }

        IReadOnlyList<SnapshotMatch> matches = await SnapshotSearch
            .FindAsync(frame, text)
            .ConfigureAwait(false);

        // Matches read while the frame went, or moved to another origin, are not given and
        // give no references.
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } moved)
        {
            return moved;
        }

        return await AnswerAsync(session, frame, text, seal, matches, layer, cancellationToken)
            .ConfigureAwait(false);
    }

    // The answer of the find: the table of the session holds the references of these matches,
    // and only of them (the table is replaced by every find), and the layer may know fields
    // the page shows whose label it does not tie to them. The answer is given only from the
    // document the checks of the frame checked: a frame that went, or moved to another origin,
    // while the layer read it, is refused.
    private static async Task<Answer> AnswerAsync(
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
            return left;
        }

        if (matches.Count is 0 && labeled.Count is 0)
        {
            // Nothing the page shows: the layer may know where the text is hidden.
            Answer none = await SnapshotSearch.NoMatchAnswerAsync(session, frame, text, cancellationToken).ConfigureAwait(false);
            return await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } gone
                ? gone
                : none;
        }

        return SnapshotSearch.FindAnswer(session, text, matches, labeled, ExitCode.Ok);
    }
}
