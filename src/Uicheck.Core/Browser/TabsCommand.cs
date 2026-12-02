using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The tabs command: it lists the open tabs in the order they came, each with its URL, and
/// names the current one (<c>2 tabs, current t2: t1 &lt;url&gt;; t2 &lt;url&gt;</c>;
/// <c>current none</c> once the current tab went).
/// </summary>
public sealed class TabsCommand : BrowserCommand
{
    /// <summary>
    /// Starts the tabs command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public TabsCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "tabs";

    /// <inheritdoc/>
    protected override bool NeedsCurrentTab => false;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) =>
        args.Length is 0 ? null : new Answer("tabs takes no arguments", ExitCode.Usage);

    /// <inheritdoc/>
    protected override Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (session.Browser is not SessionBrowser { Tabs: { } tabs })
        {
            return Task.FromResult(new Answer("browser closed: run the command again", ExitCode.Unavailable));
        }

        IReadOnlyList<Tab> open = tabs.Open;
        string current = tabs.Current?.Id ?? "none";
        string head = string.Create(
            CultureInfo.InvariantCulture,
            $"{open.Count} {(open.Count is 1 ? "tab" : "tabs")}, current {current}");
        string[] items = [.. open.Select(tab => tab.Id + " " + TabAnswers.Shown(tab.Page.Url, session.Context.Options.Profile))];
        return Task.FromResult(session.Writer.Items(Name, head, items));
    }
}
