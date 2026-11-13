namespace Uicheck.Core.Run;

/// <summary>
/// What the stale check of a run found, as the answer shows it in <c>fresh=</c>.
/// </summary>
public enum RunFreshness
{
    /// <summary>
    /// Every screen of the run was fresh: <c>fresh=yes</c>.
    /// </summary>
    Yes,

    /// <summary>
    /// The check could not tell for at least one screen: <c>fresh=unknown</c>.
    /// </summary>
    Unknown,

    /// <summary>
    /// A screen was stale and <c>--allow-stale</c> ran the tests anyway: <c>fresh=allowed</c>.
    /// </summary>
    Allowed,
}
