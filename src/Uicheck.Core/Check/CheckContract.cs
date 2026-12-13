using System.Globalization;
using Uicheck.Core.Host;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

/// <summary>
/// The constants of the check document <c>uicheck-check/1</c> and of its verdict
/// <c>uicheck-verdict/1</c>: the names of
/// the contracts, the words of the verdicts and the caps. A check is a plan with its claim, its
/// premises and its second routes: it lives with the plan it runs.
/// </summary>
public static class CheckContract
{
    /// <summary>
    /// The contract of the check this binary takes.
    /// </summary>
    public const string CheckContractName = "uicheck-check/1";

    /// <summary>
    /// The contract of the verdict this binary writes.
    /// </summary>
    public const string VerdictContractName = "uicheck-verdict/1";

    /// <summary>
    /// The most bytes a check file may hold.
    /// </summary>
    public const int MaxCheckBytes = 64 * 1024;

    /// <summary>
    /// The most bytes a verdict file may hold.
    /// </summary>
    public const int MaxVerdictBytes = 64 * 1024;

    /// <summary>
    /// The command of the host that ends the session of an attempt.
    /// </summary>
    public const string EndCommand = Host.EndCommand.CommandName;

    // The prefix of the session of an attempt: check-<id>-<n>.
    internal const string SessionPrefix = "check-";

    // The caps of the texts of a check.
    internal const int MaxClaimChars = 200;
    internal const int MaxPremiseTextChars = 200;
    internal const int MaxSrcChars = 160;
    internal const int MaxBuildChars = 64;
    internal const int MaxPremiseIdChars = 32;

    // The most premises, verify routes, and steps of one route.
    internal const int MaxPremises = 16;
    internal const int MaxRoutes = 8;
    internal const int MaxRouteSteps = 10;

    // The attempts and the backoff of a check: their ranges and their defaults.
    internal const int MinAttempts = 1;
    internal const int MaxAttempts = 3;
    internal const int DefaultAttempts = 3;
    internal const int MinBackoffSeconds = 1;
    internal const int MaxBackoffSeconds = 60;
    internal const int DefaultBackoffSeconds = 5;

    // The most characters of the first line of the stdout.
    internal const int MaxLineChars = 200;

    // The verdicts.
    internal const string VerifiedPass = "verified-pass";
    internal const string VerifiedMismatch = "verified-mismatch";
    internal const string PremiseUnconfirmed = "premise-unconfirmed";
    internal const string Flaky = "flaky";
    internal const string Unverified = "unverified";
    internal const string Blocked = "blocked";

    // The reasons a verdict of the controller names (the step reasons are the reason table's).
    internal const string SingleRoute = "single-route";
    internal const string NoBefore = "no-before";
    internal const string Untriaged = "untriaged";
    internal const string SiteDown = "site-down";
    internal const string WriteRan = "write-ran";
    internal const string Interrupted = "interrupted";
    internal const string StateLeft = "state-left";
    internal const string NoRerun = "no-rerun";
    internal const string BuildDiffers = "build";
    internal const string RoutesDiffer = "routes-differ";
    internal const string RouteMiss = "route-miss";

    // The kinds of a verify route.
    internal const string RouteNet = "net";
    internal const string RouteField = "field";
    internal const string RouteReopen = "reopen";

    // What a route that ran says of its fact: every step passed (agree), a step answered other
    // than its expectation (differ), or a step could not be read (miss); "not run" otherwise.
    internal const string RouteAgree = "agree";
    internal const string RouteDiffer = "differ";
    internal const string RouteMissed = "miss";
    internal const string RouteNotRun = "not run";

    // The end of the session of a reopen route: check-<id>-<n>-v.
    internal const string RouteSessionSuffix = "-v";

    // The time of the steps of one route, in seconds (the cleanup's own time).
    internal const int RouteSeconds = PlanContract.CleanupSeconds;

    // The flags of the fact index.
    internal const string FlagCrashed = "crashed";
    internal const string FlagFollows = "follows=";
    internal const string FlagExpectChanged = "expect-changed";
    internal const string FlagBasisChanged = "basis-changed";

    // The next words.
    internal const string NextDone = "done";
    internal const string NextHuman = "human";
    internal const string NextWait = "wait";
    internal const string NextRevise = "revise";
    internal const string NextAnswer = "answer:";
    internal const string NextObserve = "observe:";

    // The triage steps, as the verdict file lists them.
    internal const string TriageEnvironment = "environment";
    internal const string TriageRoute = "route";
    internal const string TriageRerun = "rerun";
    internal const string TriageStable = "stable";

    // The line of a check id another run holds: exit 4.
    internal const string BusyHead = "check busy: ";

    // The line of a run whose verdict lines did not reach the fact index: busy or failed.
    internal const string IndexNotClosed = "index not closed: ";

    // The line of a verdict file still over its cap with every cut made: it is not written.
    internal const string VerdictOverCap = "verdict file not written: over-cap";

    // The evidence shots of a check: at most 8, each the shot of one element after
    // a main step (or at the end of the main phases), never a basis of the verdict.
    internal const int MaxEvidence = 8;
    internal const string EvidenceEnd = "end";

    // The most bytes of the picture of one shot that is kept.
    internal const int MaxEvidenceBytes = 8 * 1024 * 1024;

    // Why a shot was not kept besides the why of its own step: the step it follows did not run;
    // its picture could not be read or written.
    internal const string EvidenceNotRun = "not-run";
    internal const string EvidenceNotSaved = "not-saved";

    // The head of the stdout line of a shot of the last attempt.
    internal const string EvidenceHead = "evidence ";

    // The most characters of the block of check report.
    internal const int MaxReportChars = 2000;

    // The fixed lines of check report and of its lint.
    internal const string ReportNoVerdict = "no verdict for check ";
    internal const string ReportBadId = "check report takes a check id of 1-48 of [a-z0-9-]";
    internal const string ReportUnreadable = "verdict not readable: ";
    internal const string LintMissing = "lint missing ";
    internal const string LintSha256 = "lint sha256-mismatch ";
    internal const string LintOutside = "lint outside ";
    internal const string LintNotRegular = "lint not-regular ";
    internal const string LintTooBig = "lint too-big ";
    internal const string LintJournalMissing = "journal-missing ";
    internal const string LintClean = "lint clean";
    internal const string LintFindings = "lint findings=";

    // The fixed lines of the md file of check report: a path that names no file, a write
    // that did not land, the line of the file written (the pictures copied beside it
    // counted), and the line that says the check carries no plan file.
    internal const string MdBadPath = "bad md path";
    internal const string MdNotWritten = "md not written: ";
    internal const string MdWritten = "md ";
    internal const string MdNoPlanFile = "reproduce: the check has no plan file";

    // The verdict words and the next words, in the order the skill lists them.
    internal static readonly string[] Verdicts =
        [VerifiedPass, VerifiedMismatch, PremiseUnconfirmed, Flaky, Unverified, Blocked];

    internal static readonly string[] NextWords =
        [NextDone, NextHuman, NextAnswer + "<q>", NextRevise, NextObserve + "<premise>", NextWait];

    // The most ends sent to a host that keeps answering busy.
    internal const int MaxEndSends = 40;

    // The jitter of the backoff: 0-20 % of it.
    internal const double MaxJitter = 0.2;

    // The most time the end of the session of an attempt goes on while the host answers busy:
    // at least the longest step (an open with its second try, a cache reopen of 45 s). It runs
    // after a cancel too.
    internal static readonly TimeSpan EndTimeout = TimeSpan.FromSeconds(90);

    // The pause between two ends of a busy host.
    internal static readonly TimeSpan EndPause = TimeSpan.FromMilliseconds(250);

    // The bases of a premise.
    internal static readonly string[] Bases = ["code", "data", "observed", "guess"];

    // The kinds of a verify route.
    internal static readonly string[] RouteKinds = ["net", "field", "reopen"];

    // The journal file of a session of the site (HostJournal: <state>/journal/<safe name>.jsonl).
    internal static string JournalPath(string stateDirectory, string session) =>
        System.IO.Path.Combine(stateDirectory, "journal", HostPaths.SafeName(session) + ".jsonl");

    // The session of an attempt of a check.
    internal static string Session(string id, int attempt) =>
        SessionPrefix + id + "-" + attempt.ToString(CultureInfo.InvariantCulture);

    // The fresh session of a reopen route of attempt n: check-<id>-<n>-v.
    internal static string RouteSession(string id, int attempt) => Session(id, attempt) + RouteSessionSuffix;

    // Tells whether the session of every attempt of a check of the id, and of its reopen routes,
    // is a session name.
    internal static bool IsSessionable(string id) =>
        HostSession.IsValidName(Session(id, MaxAttempts)) && HostSession.IsValidName(RouteSession(id, MaxAttempts));
}
