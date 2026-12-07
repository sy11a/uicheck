using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The dialog command: <c>dialog accept [&lt;text&gt;]</c> and <c>dialog dismiss</c> arm the
/// answer of the next native dialog of the session, in any of its tabs (<c>&lt;text&gt;</c> is
/// what a prompt gets on accept). One arm is set at a time: a new arm replaces the old one and
/// says so, and the arm is used up by the one dialog it answers. <c>dialog</c> alone tells the
/// arm. The answers are <c>dialog armed accept[ "&lt;text&gt;"]</c>,
/// <c>dialog armed dismiss</c>, each with <c> (replaced &lt;old arm&gt;)</c> when one was set,
/// and <c>dialog not armed</c>, all exit 0. <c>dialog disarm</c> takes the arm away with no
/// dialog answered by it and answers <c>dialog not armed</c>; the run of a plan uses it to keep
/// the arm a dialog step set to the run of the step it covers. The arm writes nothing on the
/// site.
/// </summary>
public sealed class DialogCommand : BrowserCommand
{
    /// <summary>
    /// Starts the dialog command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public DialogCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "dialog";

    /// <inheritdoc/>
    protected override bool NeedsCurrentTab => false;

    /// <inheritdoc/>
    protected override bool ReadsTab => false;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) =>
        IsDisarm(args) || DialogWords.Fit(args.ToArray()) ? null : new Answer(DialogWords.Refused, ExitCode.Usage);

    /// <inheritdoc/>
    protected override Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (IsDisarm(args))
        {
            session.Dialogs.Disarm();
            return Task.FromResult(new Answer("dialog not armed", ExitCode.Ok));
        }

        if (!DialogWords.Fit(args))
        {
            return Task.FromResult(new Answer(DialogWords.Refused, ExitCode.Usage));
        }

        if (args.Length is 0)
        {
            string told = session.Dialogs.Armed is { } armed ? "dialog armed " + Shown(armed) : "dialog not armed";
            return Task.FromResult(new Answer(told, ExitCode.Ok));
        }

        DialogArm arm = new(
            string.Equals(args[0], DialogWords.Accept, StringComparison.Ordinal),
            DialogWords.Text(args));
        DialogArm? old = session.Dialogs.Arm(arm);
        string line = "dialog armed " + Shown(arm) + (old is null ? string.Empty : " (replaced " + Shown(old) + ")");
        return Task.FromResult(new Answer(line, ExitCode.Ok));
    }

    // An arm as the answers show it: accept, with the text of a prompt quoted as the agent's
    // own, or dismiss.
    private static string Shown(DialogArm arm)
    {
        if (!arm.Accept)
        {
            return DialogWords.Dismiss;
        }

        return arm.Text is { } text ? DialogWords.Accept + " " + PageText.QuoteOwn(text, DialogWords.MaxText) : DialogWords.Accept;
    }

    // The form the run of a plan takes the arm away with: disarm, alone.
    private static bool IsDisarm(ReadOnlySpan<string> args) =>
        args.Length is 1 && string.Equals(args[0], "disarm", StringComparison.Ordinal);
}
