using Microsoft.Playwright;
using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The errors command: it tells the errors of the console and the errors of the page of the
/// current tab since the mark.
/// </summary>
public sealed class ErrorsCommand : BrowserCommand
{
    // The number of the errors the answer shows.
    private const int Shown = 5;

    /// <summary>
    /// Starts the errors command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public ErrorsCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "errors";

    /// <inheritdoc/>
    protected override bool ReadsPage => true;

    /// <inheritdoc/>
    protected override Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);

        // The tab is taken once: its errors, their counts and the mark they start at come from it
        // together. No current tab is no list: the failure is answered as a page that closed.
        TabList.ErrorsRead read = session.Browser is SessionBrowser { Tabs: { } tabs }
            ? tabs.ReadErrors(tabs.Current ?? throw new PlaywrightException("no current tab"))
            : Counted(session.Browser?.Errors ?? [], session.Mark);
        IReadOnlyList<ErrorEntry> errors = read.Errors;

        // The mark tells how far back the errors go: the mark zero means that the page
        // was opened. The tables of a tab start at the mark that reset them, or at the mark
        // of the session when the tab came. The counts count every error since then, the ones
        // whose texts the tab let go too, and the answer says when it let some go.
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{read.Console} console, {read.Page} page errors since mark {read.Mark}");
        if (read.Dropped > 0)
        {
            line += TabTables.ErrorsDropped(read.Dropped);
        }

        int shown = Math.Min(errors.Count, Shown);
        for (int index = 0; index < shown; index++)
        {
            ErrorEntry error = errors[index];
            line += "; " + error.Kind + ": " + PageText.Quote(error.Text);
        }

        // The errors are a check that failed: the answer says so with its exit code.
        ExitCode code = read.Console + read.Page is 0 ? ExitCode.Ok : ExitCode.CheckFalse;
        return Task.FromResult(new Answer(line, code));
    }

    // The errors of a browser without tabs, counted by their kind from the mark of the session.
    private static TabList.ErrorsRead Counted(IReadOnlyList<ErrorEntry> errors, int mark)
    {
        int console = 0;
        int page = 0;
        foreach (ErrorEntry error in errors)
        {
            if (error.Kind is "console")
            {
                console++;
            }
            else if (error.Kind is "page")
            {
                page++;
            }
        }

        return new TabList.ErrorsRead(errors, mark, console, page, Dropped: 0);
    }
}
