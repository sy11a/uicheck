namespace Uicheck.Core.Plan;

/// <summary>
/// The constants of the execution contract v1:
/// the names of the contracts, the allow-list of the commands and the caps. The caps are
/// constants of the binary, so the cost of a run is known before it runs.
/// </summary>
public static class PlanContract
{
    /// <summary>
    /// The contract of the plan this binary takes.
    /// </summary>
    public const string PlanContractName = "uicheck-plan/1";

    /// <summary>
    /// The contract of the result this binary writes.
    /// </summary>
    public const string ResultContractName = "uicheck-result/1";

    /// <summary>
    /// The most bytes a plan file may hold.
    /// </summary>
    public const int MaxPlanBytes = 64 * 1024;

    /// <summary>
    /// The most bytes a result file may hold.
    /// </summary>
    public const int MaxResultBytes = 64 * 1024;

    /// <summary>
    /// The command of the host that sets the current tab of the session at the main frame of its
    /// page before a run or a second route of a check takes its first step; never a step.
    /// </summary>
    public const string TopCommand = "top";

    /// <summary>
    /// The prefix of the session of a plan: the session is <c>plan-&lt;id&gt;</c>.
    /// </summary>
    public const string SessionPrefix = "plan-";

    // The default and the most steps of pre and steps together.
    internal const int DefaultSteps = 40;
    internal const int MaxSteps = 100;

    // The most steps of cleanup and of evidence, each.
    internal const int MaxSideSteps = 10;

    // The default and the most run time of the main phases, in seconds.
    internal const int DefaultRunSeconds = 300;
    internal const int MaxRunSeconds = 900;

    // The run time of cleanup, its own.
    internal const int CleanupSeconds = 60;

    // The most wait of a read with within_s, in seconds, and the time between two tries.
    internal const double MaxWithinSeconds = 30;
    internal const int RetryMilliseconds = 250;

    // The default, the least and the most characters of the stdout of a run.
    internal const int DefaultOutChars = 2000;
    internal const int MinOutChars = 200;
    internal const int MaxOutChars = 8000;

    // The most characters of the summary line and of one non-pass line, and the most non-pass lines.
    internal const int MaxSummaryChars = 200;
    internal const int MaxLineChars = 300;
    internal const int MaxNonPassLines = 5;

    // The 3-error breaker under on_fail continue.
    internal const int BreakerErrors = 3;

    // The most characters of an answer in the result file, and of a want.
    internal const int MaxAnswerChars = 400;
    internal const int MaxWantChars = 100;

    // The caps of the texts of a plan.
    internal const int MaxIdChars = 48;
    internal const int MaxStepIdChars = 32;
    internal const int MaxFieldChars = 256;
    internal const int MaxPathChars = 128;
    internal const int MaxSrcChars = 160;
    internal const int MaxBriefKeyChars = 128;
    internal const int MaxTargets = 32;
    internal const int MaxTargetChars = 128;
    internal const int MaxDataEntries = 32;
    internal const int MaxDataKeyChars = 32;
    internal const int MaxValueChars = 64;

    // The length of the nonce of a run.
    internal const int NonceChars = 6;

    // The most depth of the JSON of a plan: plan, phase, step, expect.
    internal const int MaxDepth = 8;

    // The commands a plan may run (v1). Anything else refuses the whole plan. A dialog step, like
    // a mark, changes only the session's own state: it neither reads nor writes.
    internal static readonly string[] Commands =
        ["open", "get", "set", "act", "press", "hover", "tab", "frame", "dialog", "mark", "net", "errors", "find", "cache", "shot"];

    // The commands that only read: they alone may wait with within_s. A tab step reads when it
    // switches the current tab; a tab step that opens or closes a tab writes (PlanStep). A frame
    // step reads: it only picks the frame the next steps address.
    internal static readonly string[] Reads = ["get", "hover", "net", "errors", "find", "cache", "tab", "frame"];

    // The parts of a data key that look like a secret, in lower case.
    internal static readonly string[] SecretParts = ["passw", "secret", "token", "cookie", "apikey"];
}
