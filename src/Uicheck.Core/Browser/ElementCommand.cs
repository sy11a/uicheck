using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The base of the commands that work on one element of the page: they resolve the
/// address of the element, wait for it, and then do their work on it.
/// </summary>
public abstract class ElementCommand : BrowserCommand
{
    /// <summary>
    /// The most arguments of each command of an element, by name: the lookup of the client.
    /// The values are the constants of the commands themselves, so that the lookup cannot
    /// drift from the commands.
    /// </summary>
    public static IReadOnlyDictionary<string, int> ArgumentMaximums { get; } =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["act"] = ActCommand.MaxArgumentCount,
            ["get"] = GetCommand.MaxArgumentCount,
            ["set"] = SetCommand.MaxArgumentCount,
            ["press"] = PressCommand.MaxArgumentCount,
            ["hover"] = HoverCommand.MaxArgumentCount,
            ["shot"] = ShotCommand.MaxArgumentCount,
        };

    /// <summary>
    /// The line that refuses the words of a command of an element, or null when the command
    /// takes them: at most its maximum (the lookup above). The client says the line in front
    /// of the number of a refused step of a do, before the first step runs.
    /// </summary>
    /// <param name="command">The name of the command.</param>
    /// <param name="count">The number of the words the command would run with.</param>
    /// <returns>The refusal line, or null when the words may run.</returns>
    public static string? TooManyLine(string command, int count)
    {
        return ArgumentMaximums.TryGetValue(command, out int maximum) && count > maximum
            ? Line(command)
            : null;
    }

    /// <summary>
    /// The line that refuses a suffix of an address on a command that does not answer one:
    /// a suffix asks a read of the element, and only the get gives one.
    /// </summary>
    internal const string SuffixReadsLine = "suffixes are for reads";

    // The line of a command of an element with more words than it takes: it names the
    // command, never the address. The press says its own line.
    private static string Line(string command)
    {
        return command is "press"
            ? PressCommand.UsageLine
            : command + ArgumentMaximums[command] switch
            {
                1 => " takes one argument",
                2 => " takes two arguments",
                _ => " takes " + ArgumentMaximums[command].ToString(CultureInfo.InvariantCulture) + " arguments",
            };
    }

    /// <summary>
    /// Starts a command that works on one element of the page.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    protected ElementCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <summary>
    /// The most arguments the command takes: the address, and what it needs besides it.
    /// </summary>
    protected virtual int MaxArguments => 1;

    /// <summary>
    /// Tells whether the command answers the suffixes of an address (the count, the box
    /// and the style of the element): only a read of an element does.
    /// </summary>
    protected virtual bool AnswersSuffixes => false;

    // The answer of the command with more words than it takes: the count is strict, and
    // the line names the command, never the address.
    protected Answer TooMany() => new(Line(Name), ExitCode.Usage);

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
            return new Answer(Name + " needs an address", ExitCode.Usage);
        }

        if (args.Length > MaxArguments)
        {
            // The count is strict: more words are refused before the address is resolved,
            // so no page is touched and no layer is read.
            return TooMany();
        }

        IFrame? frame = AddressedFrame(session);
        if (frame is null)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        return await AnswerAsync(session, frame, args, cancellationToken).ConfigureAwait(false);
    }

    // The answer of the command on the address of its first argument: the resolution of
    // the address, the refusals of what it brought, the journal of the address, and the
    // work on the element once it is there.
    private async Task<Answer> AnswerAsync(
        HostSession session,
        IFrame frame,
        string[] args,
        CancellationToken cancellationToken)
    {
        AddressResolution resolution = await AddressResolver
            .ResolveAsync(frame, args[0], session, session.Context.Options.SiteLayer, Name, cancellationToken)
            .ConfigureAwait(false);
        if (resolution.Direct is not null && args.Length > 1)
        {
            // The direct answer of the layer answers the address alone: more arguments are
            // a usage failure, and the address is not read another way. The strict count
            // above refuses more than the command takes before any of this; this stays for
            // the commands that take two (set, press), whose word besides the address has
            // nowhere to go when the layer answers the address alone.
            return OneArgument(Name);
        }

        if (resolution.Address?.Suffix is not null && !AnswersSuffixes)
        {
            // A suffix asks a read of the element: a command that acts on it refuses it
            // before the element is waited for, and the journal keeps nothing.
            return new Answer(SuffixReadsLine, ExitCode.Usage);
        }

        if (resolution.Direct is not null)
        {
            // The layer answered the question without an element: its answer is the answer
            // of the command, and the journal keeps the address as the agent typed it.
            session.Address = args[0];
        }
        else if (resolution.Address is { } resolved)
        {
            // The journal holds the address of the command, be it there or not.
            session.Address = resolved.Logical;
            session.Locator = resolved.Concrete;
        }

        return await RunResolvedAsync(
            frame,
            resolution,
            args[0],
            ReadsTab,
            async address => await RunElementAsync(address, args, session, cancellationToken).ConfigureAwait(false),
            cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Runs the work of an element command in a frame without a session: the address is
    /// resolved and waited for, the work runs on the first element, and the answer says
    /// how many there were. A parked test replays its steps this way.
    /// The caller owes the probe of the login and the map of the exceptions that
    /// <see cref="BrowserCommand"/> gives the host.
    /// </summary>
    /// <param name="frame">The frame the step runs in: the main frame of the page, or the current frame.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="command">The name of the command.</param>
    /// <param name="args">The arguments of the command: the address first.</param>
    /// <param name="reads">True when the work reads the element (its answer is data of the
    /// frame); false when it acts on it.</param>
    /// <param name="work">The work of the command on the element.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> RunOnPageAsync(
        IFrame frame,
        ISiteLayer? layer,
        string command,
        IReadOnlyList<string> args,
        bool reads,
        Func<Address, Task<Answer>> work,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(args);

        if (args.Count is 0)
        {
            return new Answer(command + " needs an address", ExitCode.Usage);
        }

        if (ArgumentMaximums.TryGetValue(command, out int maximum) && args.Count > maximum)
        {
            // The count is strict: more words are refused before the address is resolved,
            // so no page is touched and no layer is read.
            return new Answer(Line(command), ExitCode.Usage);
        }

        AddressResolution resolution = await AddressResolver
            .ResolveAsync(frame, args[0], session: null, layer, command, cancellationToken)
            .ConfigureAwait(false);
        if (resolution.Direct is not null && args.Count > 1)
        {
            // The direct answer of the layer answers the address alone: more arguments are
            // a usage failure, and the address is not read another way. The strict count
            // above refuses more than the command takes before any of this; this stays for
            // the commands that take two (set, press), whose word besides the address has
            // nowhere to go when the layer answers the address alone.
            return OneArgument(command);
        }

        if (resolution.Address?.Suffix is not null && command is not "get")
        {
            // A suffix asks a read of the element: only the get answers one, here as in a
            // session, and the element is not waited for.
            return new Answer(SuffixReadsLine, ExitCode.Usage);
        }

        return await RunResolvedAsync(frame, resolution, args[0], reads, work, cancellationToken).ConfigureAwait(false);
    }

    // The usage failure of a command with more arguments than the direct answer of the
    // layer takes: the line names the command, never the address.
    private static Answer OneArgument(string command) =>
        new(command + " takes one argument for this address", ExitCode.Usage);

    // The work on a resolved address: the direct answer of the layer, the failure of the
    // address, or the work on the first element once it is there. The frame may go, or move to
    // another origin, while the element is waited for and while it is read: the work runs only
    // in a frame that may still be read, and what a read took from a frame that may no longer be
    // read is not given. A work that acts keeps its own answer: it says what it did.
    private static async Task<Answer> RunResolvedAsync(
        IFrame frame,
        AddressResolution resolution,
        string text,
        bool reads,
        Func<Address, Task<Answer>> work,
        CancellationToken cancellationToken)
    {
        if (resolution.Direct is { } direct)
        {
            return direct;
        }

        if (resolution.Address is not { } address)
        {
            return resolution.Failure ?? new Answer("bad address: " + text, ExitCode.Usage);
        }

        // The count of a suffix read is data even when it is zero: a count skips the wait
        // of the element, whose miss would answer not found instead of the zero it counts.
        // The other reads wait for the element, as the work of every element command does.
        bool counts = address.Suffix?.Kind is ElementSuffixKind.Count;
        Answer? missing = counts
            ? null
            : await AddressResolver
                .WaitAsync(address.Locator, address.Logical, cancellationToken)
                .ConfigureAwait(false);

        // The checks around the work are sealed: a read is given only from the document both
        // checked. The check before marks the document as it is after the wait.
        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } before)
        {
            return before;
        }

        if (missing is not null)
        {
            return missing;
        }

        Answer answer = await work(address).ConfigureAwait(false);
        if (reads && await FrameScope.RefusalAsync(frame, text, seal, cancellationToken).ConfigureAwait(false) is { } after)
        {
            return after;
        }

        if (address.Count > 1 && !counts)
        {
            // The address named more than one element: the first one is used, and the
            // answer says how many there were. A count is its own note of how many there
            // are, and it never carries this one.
            return new Answer(
                answer.Line + " (1 of " + address.Count.ToString(CultureInfo.InvariantCulture) + ")",
                answer.Code);
        }

        return answer;
    }

    /// <summary>
    /// Works on the element of the address.
    /// </summary>
    /// <param name="address">The address of the element.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="session">The session the command runs in.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    protected abstract Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken);

    /// <summary>
    /// Works on the element of the address.
    /// </summary>
    /// <param name="address">The address of the element.</param>
    /// <param name="args">The arguments of the command.</param>
    /// <param name="session">The session the command runs in.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    protected Task<Answer> RunElementAsync(
        Address address,
        ReadOnlySpan<string> args,
        HostSession session,
        CancellationToken cancellationToken) =>
        RunElementAsync(address, args.ToArray(), session, cancellationToken);
}
