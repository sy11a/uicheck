using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The errors command: it tells the errors of the console and the errors of the page
/// since the mark (decision 0002 B7).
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

        IReadOnlyList<ErrorEntry> errors = session.Browser?.Errors ?? [];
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

        // The mark tells how far back the errors go: the mark zero means that the page
        // was opened.
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{console} console, {page} page errors since mark {session.Mark}");

        int shown = Math.Min(errors.Count, Shown);
        for (int index = 0; index < shown; index++)
        {
            ErrorEntry error = errors[index];
            line += "; " + error.Kind + ": " + PageText.Quote(error.Text);
        }

        // The errors are a check that failed: the answer says so with its exit code.
        ExitCode code = console + page is 0 ? ExitCode.Ok : ExitCode.CheckFalse;
        return Task.FromResult(new Answer(line, code));
    }
}
