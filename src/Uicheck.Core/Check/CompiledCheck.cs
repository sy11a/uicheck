using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

/// <summary>
/// A check that passed the strict reading and the validator (section 2.2): its plan compiled for
/// the session of its first attempt, its premises and verify routes checked, and the cap of its
/// best verdict known. Nothing ran yet.
/// </summary>
public sealed class CompiledCheck
{
    // Starts a compiled check; the reader alone makes one.
    internal CompiledCheck()
    {
    }

    /// <summary>
    /// The id of the check.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The SHA-256 of the bytes of the check file, in lower-case hex.
    /// </summary>
    public required string Sha256 { get; init; }

    /// <summary>
    /// The plan of the check, compiled for the session of its first attempt.
    /// </summary>
    public required CompiledPlan Plan { get; init; }

    /// <summary>
    /// The site the check runs on: the plan's, or the command line's.
    /// </summary>
    public string Site => Plan.Site;

    // The claim of the check: echoed only into the verdict file.
    internal string Claim { get; init; } = string.Empty;

    // The build the check expects, as its quote; null when it names none.
    internal string? Build { get; init; }

    // The premises, in the order of the file.
    internal IReadOnlyList<CheckPremise> Premises { get; init; } = [];

    // The verify routes, in the order of the file.
    internal IReadOnlyList<CheckRoute> Routes { get; init; } = [];

    // The evidence shots, in the order of the file (section 2.9).
    internal IReadOnlyList<CheckEvidence> Evidence { get; init; } = [];

    // The full path of the check file the command line named; null when none is known (the
    // report lints its SHA-256 while it is still there).
    internal string? File { get; init; }

    // The attempts and the backoff of the check (S4 uses them; S3 runs one attempt).
    internal int Attempts { get; init; } = CheckContract.DefaultAttempts;

    internal int BackoffSeconds { get; init; } = CheckContract.DefaultBackoffSeconds;

    // Tells whether the check opts out of the before-read rule ("before": "none").
    internal bool BeforeNone { get; init; }

    // Tells whether the check declares its writes undone by its cleanup ("rerun": "safe").
    internal bool RerunSafe { get; init; }

    // The cap of the best verdict: no-before when a judged step follows a write with no
    // differing read of its address before the first write; null when there is none.
    internal string? Cap { get; set; }

    // The judged step the cap names; null with no cap.
    internal string? CapStep { get; set; }
}
