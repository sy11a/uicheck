using System.Globalization;
using System.Text;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The tree command: it shows the aria snapshot of a region of the page, cut to a depth,
/// and it gives the elements of it the references the agent may use.
/// </summary>
public sealed class TreeCommand : BrowserCommand
{
    // The depth of the tree when the agent names none.
    private const int DefaultDepth = 3;

    // The option that names the depth of the tree.
    private const string DepthOption = "--depth";

    /// <summary>
    /// Starts the tree command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public TreeCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "tree";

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

        (string? region, int depth, Answer? failure) = Read(args);
        if (failure is not null)
        {
            return failure;
        }

        if (region is null)
        {
            return new Answer("tree needs a region", ExitCode.Usage);
        }
        IFrame? frame = AddressedFrame(session);
        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        AddressResolution resolution = await AddressResolver
            .ResolveAsync(frame, region, session, session.Context.Options.SiteLayer, Name, cancellationToken)
            .ConfigureAwait(false);
        return await RunResolvedAsync(
            frame,
            resolution,
            region,
            address =>
            {
                session.Address = address.Logical;
                session.Locator = address.Concrete;
            },
            async address =>
            {
                string snapshot = await address.Locator.AriaSnapshotAsync().ConfigureAwait(false);

                // A snapshot taken while the frame went, or moved to another origin, gives no
                // references and no spill.
                return await FrameScope.RefusalAsync(frame, region, cancellationToken).ConfigureAwait(false)
                    ?? Show(session, snapshot, address.Concrete, depth);
            },
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs work on the region of a tree in a frame without a session: the region is
    /// resolved and waited for as the tree command does, and a region the tree command
    /// refuses gives the answer of the tree command. The caller owes the
    /// probe of the login and the map of the exceptions that <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="frame">The frame the step runs in: the main frame of the page, or the current frame.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="region">The address of the region.</param>
    /// <param name="work">The work on the region once it is there.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the work, or the answer of the tree command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IFrame frame,
        ISiteLayer? layer,
        string region,
        Func<Address, Task<Answer>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(region);
        ArgumentNullException.ThrowIfNull(work);

        AddressResolution resolution = await AddressResolver
            .ResolveAsync(frame, region, session: null, layer, "tree", cancellationToken)
            .ConfigureAwait(false);
        return await RunResolvedAsync(frame, resolution, region, resolved: null, work, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The answer of a region in a frame that may no longer be read, as the tree command gives
    /// it: a frame that went (exit 1), or one whose document moved to another origin than the
    /// page or that the page may no longer reach (exit 3). Null for the main frame and for a frame
    /// that may be read. A parked test asks it after it took the snapshots of a region. The caller
    /// owes the map of the exceptions, as for <see cref="RunOnPageAsync"/>.
    /// </summary>
    /// <param name="frame">The frame of the region.</param>
    /// <param name="region">The address of the region.</param>
    /// <param name="cancellationToken">The token that stops the check.</param>
    /// <returns>The answer of the caller; null when the frame may be read.</returns>
    /// <exception cref="TimeoutException">The page did not answer the check in time.</exception>
    [CLSCompliant(false)]
    public static async Task<Answer?> FrameRefusalAsync(IFrame frame, string region, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(region);
        Answer? refused = await FrameScope.RefusalAsync(frame, region, cancellationToken).ConfigureAwait(false);
        return refused;
    }

    // The work on a resolved region: the failure of the address, or the work once the
    // region is there. The journal hears of the address before the wait. The frame may go, or
    // move to another origin, while the region is waited for and while it is read: the work runs
    // only in a frame that may still be read, and its answer is given only from one.
    private static async Task<Answer> RunResolvedAsync(
        IFrame frame,
        AddressResolution resolution,
        string region,
        Action<Address>? resolved,
        Func<Address, Task<Answer>> work,
        CancellationToken cancellationToken)
    {
        if (resolution.Address is not { } address)
        {
            return resolution.Failure ?? new Answer("bad address: " + region, ExitCode.Usage);
        }

        resolved?.Invoke(address);

        Answer? missing = await AddressResolver
            .WaitAsync(address.Locator, address.Logical, cancellationToken)
            .ConfigureAwait(false);
        if (await FrameScope.RefusalAsync(frame, region, cancellationToken).ConfigureAwait(false) is { } before)
        {
            return before;
        }

        if (missing is not null)
        {
            return missing;
        }

        Answer answer = await work(address).ConfigureAwait(false);
        return await FrameScope.RefusalAsync(frame, region, cancellationToken).ConfigureAwait(false) ?? answer;
    }

    // The arguments of the tree: the region and the depth of it.
    private static (string? Region, int Depth, Answer? Failure) Read(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        string? region = null;
        int depth = DefaultDepth;
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            if (!string.Equals(argument, DepthOption, StringComparison.Ordinal))
            {
                region ??= argument;
                continue;
            }

            if (index + 1 >= args.Length)
            {
                return (region, depth, new Answer("tree needs a depth", ExitCode.Usage));
            }

            string text = args[index + 1];
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out depth) || depth < 1)
            {
                return (region, depth, new Answer("bad depth: " + text, ExitCode.Usage));
            }

            index++;
        }

        return (region, depth, null);
    }

    // The tree of the region: the lines of the snapshot that are in the depth, and the
    // reference of every element of them that has a name.
    private static Answer Show(HostSession session, string snapshot, string scope, int depth)
    {
        IReadOnlyList<SnapshotLine> lines = Snapshot.Parse(snapshot);
        Dictionary<(string Role, string Name), int> seen = [];
        List<SnapshotLine> shown = [];
        List<SnapshotMatch?> matches = [];
        foreach (SnapshotLine line in lines)
        {
            SnapshotMatch? match = null;
            if (line.Name is not null)
            {
                // The place of the element among the ones with the same role and name:
                // the reference of it finds it again.
                (string Role, string Name) key = (line.Role, line.Name);
                int index = seen.GetValueOrDefault(key);
                seen[key] = index + 1;
                match = new SnapshotMatch(line.Role, line.Name, index);
            }

            if (line.Level >= depth)
            {
                continue;
            }

            shown.Add(line);
            matches.Add(match);
        }

        List<SnapshotMatch> named = [];
        foreach (SnapshotMatch? match in matches)
        {
            if (match is not null)
            {
                named.Add(match);
            }
        }

        // The table of the session holds the references of the tree, and only of them.
        SnapshotSearch.Publish(session, named, scope);

        StringBuilder builder = new();
        for (int index = 0; index < shown.Count; index++)
        {
            builder.Append(Line(shown[index], matches[index]));
        }

        // The tree may be longer than the cap: the writer spills it and the answer
        // points to the spill.
        return session.Writer.Line(builder.ToString(), ExitCode.Ok, "tree");
    }

    // The line of an element of the tree: the role, the attributes and the reference of
    // it are the shape of the element, the name and the value of it are text of the page
    // and they are quoted.
    private static string Line(SnapshotLine line, SnapshotMatch? match)
    {
        StringBuilder builder = new();
        builder.Append(' ', 2 * line.Level);
        builder.Append("- ").Append(line.Role);
        if (line.Name is not null)
        {
            builder.Append(' ').Append(PageText.Quote(line.Name));
        }

        if (line.Attributes is not null)
        {
            builder.Append(line.Attributes);
        }

        if (match is not null)
        {
            builder.Append(" [").Append(match.Reference).Append(']');
        }

        if (line.Value is not null)
        {
            builder.Append(": ").Append(PageText.Quote(line.Value));
        }

        builder.Append('\n');
        return builder.ToString();
    }
}
