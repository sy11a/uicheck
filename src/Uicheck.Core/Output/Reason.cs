using System.Globalization;

namespace Uicheck.Core.Output;

/// <summary>
/// The reason vocabulary: one table from producer to
/// reason word and class. The judge and the runner take their <c>why</c> from it; <c>check run</c>
/// takes its action from the class. Words that existed before the table keep their spelling.
/// </summary>
public static class Reason
{
    // The words of the environment, for a while (env-transient).
    internal const string Timeout = "timeout";
    internal const string Busy = "busy";
    internal const string NotReady = "not-ready";
    internal const string SiteTimeout = "site-timeout";
    internal const string SiteRefused = "site-refused";
    internal const string SiteError = "site-error";
    internal const string Restart = "restart";
    internal const string RunTime = "run-time";

    // The words of the environment, until a human acts (env-terminal). "site" is any other
    // unavailable site or host (the word plan run printed before the table); "stopped" a run
    // stopped from outside (the controller makes it an interrupt).
    internal const string Login = "login";
    internal const string Setup = "setup";
    internal const string Site = "site";
    internal const string Stopped = "stopped";

    // The words of an address that did not ground (grounding); "judge" an answer the judge
    // could not read.
    internal const string Miss = "miss";
    internal const string Hidden = "hidden";
    internal const string Ambiguous = "ambiguous";
    internal const string StaleRef = "stale-ref";
    internal const string FrameGone = "frame-gone";
    internal const string Cut = "cut";
    internal const string Judge = "judge";

    // The words of a page that answered other than predicted (prediction).
    internal const string Value = "value";
    internal const string Num = "num";
    internal const string Rows = "rows";
    internal const string Net = "net";
    internal const string Errors = "errors";
    internal const string Stale = "stale";
    internal const string Count = "count";
    internal const string Exit = "exit";

    // A native dialog of the page that no arm answered came while the step ran (prediction: the
    // page's own behaviour, whatever else the step expected).
    internal const string Dialog = "dialog";

    // The word of words the host refused (caller).
    internal const string Usage = "usage";

    // The why of a cleanup step skipped because no step of pre and steps passed; never the
    // reason of a verdict.
    internal const string NoPass = "no-pass";

    // The head and the key of the answer of an open.
    private const string OpenedHead = "opened ";
    private const string StatusKey = " status=";

    /// <summary>
    /// Gets the table, in the order it is read: the first row that meets an answer gives its word.
    /// </summary>
    public static IReadOnlyList<ReasonRow> Table { get; } =
    [
        // The environment, for a while.
        new("site timeout: ", ReasonMatch.Prefix, (int)ExitCode.Timeout, SiteTimeout, ReasonClass.EnvTransient, CheckOnly: false),
        new("busy: ", ReasonMatch.Prefix, (int)ExitCode.Timeout, Busy, ReasonClass.EnvTransient, CheckOnly: true),
        new("screen not ready: ", ReasonMatch.Prefix, (int)ExitCode.Timeout, NotReady, ReasonClass.EnvTransient, CheckOnly: true),
        new("site unavailable: ", ReasonMatch.Prefix, (int)ExitCode.Unavailable, SiteRefused, ReasonClass.EnvTransient, CheckOnly: false),

        // The environment, until a human acts.
        new("login expired: ", ReasonMatch.Prefix, (int)ExitCode.Unavailable, Login, ReasonClass.EnvTerminal, CheckOnly: true),
        new("login renewed: ", ReasonMatch.Prefix, (int)ExitCode.Unavailable, Login, ReasonClass.EnvTerminal, CheckOnly: true),
        new("login state refused: ", ReasonMatch.Prefix, (int)ExitCode.Unavailable, Login, ReasonClass.EnvTerminal, CheckOnly: true),
        new("no profile for site ", ReasonMatch.Prefix, (int)ExitCode.Unavailable, Setup, ReasonClass.EnvTerminal, CheckOnly: true),
        new("browser not installed", ReasonMatch.Prefix, (int)ExitCode.Unavailable, Setup, ReasonClass.EnvTerminal, CheckOnly: true),

        // The address did not ground.
        new("unknown ref: ", ReasonMatch.Prefix, (int)ExitCode.Usage, StaleRef, ReasonClass.Grounding, CheckOnly: true),
        new(" (ambiguous)", ReasonMatch.Suffix, (int)ExitCode.Usage, Ambiguous, ReasonClass.Grounding, CheckOnly: true),
        new(" (ambiguous: use a ref)", ReasonMatch.Suffix, (int)ExitCode.Usage, Ambiguous, ReasonClass.Grounding, CheckOnly: true),
        new(" (ambiguous: use a ref or a field address)", ReasonMatch.Suffix, (int)ExitCode.Usage, Ambiguous, ReasonClass.Grounding, CheckOnly: true),
        new("unknown field: ", ReasonMatch.Prefix, Exit: null, Miss, ReasonClass.Grounding, CheckOnly: false),
        new("not found: ", ReasonMatch.Prefix, Exit: null, Miss, ReasonClass.Grounding, CheckOnly: false),
        new("0 matches: ", ReasonMatch.Prefix, Exit: null, Miss, ReasonClass.Grounding, CheckOnly: false),
        new("unknown ref: ", ReasonMatch.Prefix, Exit: null, Miss, ReasonClass.Grounding, CheckOnly: false),
        new("not shown: ", ReasonMatch.Prefix, Exit: null, Hidden, ReasonClass.Grounding, CheckOnly: false),
        new("no frame ", ReasonMatch.Prefix, Exit: null, Miss, ReasonClass.Grounding, CheckOnly: false),
        new("frame gone: ", ReasonMatch.Prefix, Exit: null, FrameGone, ReasonClass.Grounding, CheckOnly: false),
        new("no focus in frame: ", ReasonMatch.Prefix, Exit: null, Miss, ReasonClass.Grounding, CheckOnly: false),
        new("no focus: ", ReasonMatch.Prefix, Exit: null, Hidden, ReasonClass.Grounding, CheckOnly: false),
        new("0 visible; ", ReasonMatch.Prefix, Exit: null, Hidden, ReasonClass.Grounding, CheckOnly: false),

        // The exits no prefix above names.
        new("exit 4", ReasonMatch.Producer, (int)ExitCode.Timeout, Timeout, ReasonClass.EnvTransient, CheckOnly: false),
        new("exit 3", ReasonMatch.Producer, (int)ExitCode.Unavailable, Site, ReasonClass.EnvTerminal, CheckOnly: false),
        new("exit 2", ReasonMatch.Producer, (int)ExitCode.Usage, Usage, ReasonClass.Caller, CheckOnly: false),

        // The judge and the runner.
        new("open status=500-599", ReasonMatch.Producer, (int)ExitCode.Ok, SiteError, ReasonClass.EnvTransient, CheckOnly: true),
        new("runner restart after a mark", ReasonMatch.Producer, Exit: null, Restart, ReasonClass.EnvTransient, CheckOnly: false),
        new("runner run time", ReasonMatch.Producer, Exit: null, RunTime, ReasonClass.EnvTransient, CheckOnly: false),
        new("runner interrupted", ReasonMatch.Producer, Exit: null, Stopped, ReasonClass.EnvTerminal, CheckOnly: false),
        new("judge unread answer", ReasonMatch.Producer, Exit: null, Judge, ReasonClass.Grounding, CheckOnly: false),
        new("judge cut quote", ReasonMatch.Producer, Exit: null, Cut, ReasonClass.Grounding, CheckOnly: false),
        new("judge value", ReasonMatch.Producer, Exit: null, Value, ReasonClass.Prediction, CheckOnly: false),
        new("judge num", ReasonMatch.Producer, Exit: null, Num, ReasonClass.Prediction, CheckOnly: false),
        new("judge rows", ReasonMatch.Producer, Exit: null, Rows, ReasonClass.Prediction, CheckOnly: false),
        new("judge net", ReasonMatch.Producer, Exit: null, Net, ReasonClass.Prediction, CheckOnly: false),
        new("judge errors", ReasonMatch.Producer, Exit: null, Errors, ReasonClass.Prediction, CheckOnly: false),
        new("judge stale", ReasonMatch.Producer, Exit: null, Stale, ReasonClass.Prediction, CheckOnly: false),
        new("judge count", ReasonMatch.Producer, Exit: null, Count, ReasonClass.Prediction, CheckOnly: false),
        new("judge exit", ReasonMatch.Producer, Exit: null, Exit, ReasonClass.Prediction, CheckOnly: false),
        new("runner unarmed dialog", ReasonMatch.Producer, Exit: null, Dialog, ReasonClass.Prediction, CheckOnly: false),
    ];

    /// <summary>
    /// The word the table gives an answer of an exit the step did not expect: the first prefix or
    /// suffix row of that exit that meets the line, then the row of the bare exit 2, 3 or 4. The
    /// rows of any exit (a missed address) are <see cref="MissOf"/>'s. Rows that hold inside a
    /// check alone are skipped outside one.
    /// </summary>
    /// <param name="code">The exit code of the answer.</param>
    /// <param name="line">The answer line.</param>
    /// <param name="inCheck">Tells whether the answer belongs to a step of a check.</param>
    /// <returns>The word, or null when no row meets the answer.</returns>
    public static string? Of(int code, string line, bool inCheck)
    {
        ArgumentNullException.ThrowIfNull(line);
        ReasonRow? row = Table.FirstOrDefault(row => (inCheck || !row.CheckOnly) && row.Exit == code && Meets(row, line));
        return row?.Word;
    }

    /// <summary>
    /// The word of an answer that missed its address, of any exit: miss, hidden, frame-gone, or
    /// null.
    /// </summary>
    /// <param name="line">The answer line.</param>
    /// <returns>The word, or null.</returns>
    public static string? MissOf(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        ReasonRow? row = Table.FirstOrDefault(row => row.Match is ReasonMatch.Prefix && row.Exit is null
            && line.StartsWith(row.Producer, StringComparison.Ordinal));
        return row?.Word;
    }

    /// <summary>
    /// The class of a word; null for a word the table does not hold.
    /// </summary>
    /// <param name="word">The reason word.</param>
    /// <returns>The class, or null.</returns>
    public static ReasonClass? ClassOf(string? word)
    {
        ReasonRow? row = Table.FirstOrDefault(row => string.Equals(row.Word, word, StringComparison.Ordinal));
        return row?.Class;
    }

    /// <summary>
    /// The name of a class as it is written: lower case, its words joined by a hyphen.
    /// </summary>
    /// <param name="reasonClass">The class.</param>
    /// <returns>env-transient, env-terminal, grounding, prediction or caller.</returns>
    public static string NameOf(ReasonClass reasonClass)
    {
        return reasonClass switch
        {
            ReasonClass.EnvTransient => "env-transient",
            ReasonClass.EnvTerminal => "env-terminal",
            ReasonClass.Grounding => "grounding",
            ReasonClass.Prediction => "prediction",
            _ => "caller",
        };
    }

    /// <summary>
    /// Tells whether the answer of an open names a status of 500-599
    /// (<c>opened &lt;url&gt; status=5xx</c>): the status comes right after the address.
    /// </summary>
    /// <param name="line">The answer line of the open.</param>
    /// <returns>True for a server error.</returns>
    public static bool IsServerError(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return OpenStatus(line) is >= 500 and <= 599;
    }

    /// <summary>
    /// The status the answer of an open names (<c>opened &lt;url&gt; status=NNN</c>, right after
    /// the address); null when it names none (an open names a status from 400 on only). An
    /// address that ends with <c>;</c> ran into the note of the answer: no status follows it.
    /// </summary>
    /// <param name="line">The answer line of the open.</param>
    /// <returns>The status, or null.</returns>
    internal static int? OpenStatus(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        int space = line.StartsWith(OpenedHead, StringComparison.Ordinal) ? line.IndexOf(' ', OpenedHead.Length) : -1;
        if (space < 0 || line[space - 1] == ';' || !line.AsSpan(space).StartsWith(StatusKey, StringComparison.Ordinal))
        {
            return null;
        }

        int at = space + StatusKey.Length;
        bool whole = line.Length == at + 3 || (line.Length > at + 3 && line[at + 3] is ' ' or ';');
        return whole && line.Length >= at + 3
            && int.TryParse(line.AsSpan(at, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int status)
            ? status
            : null;
    }

    // Tells whether a prefix, suffix or bare-exit row meets the answer line.
    private static bool Meets(ReasonRow row, string line)
    {
        return row.Match switch
        {
            ReasonMatch.Prefix => line.StartsWith(row.Producer, StringComparison.Ordinal),
            ReasonMatch.Suffix => line.EndsWith(row.Producer, StringComparison.Ordinal),
            _ => row.Producer.StartsWith("exit ", StringComparison.Ordinal),
        };
    }
}
