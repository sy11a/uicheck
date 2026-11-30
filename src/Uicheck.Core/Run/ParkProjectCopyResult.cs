using Uicheck.Core.Output;

namespace Uicheck.Core.Run;

/// <summary>
/// The answer of the copy of the test project: the counts of the files it copied, or the
/// usage answer it was refused with.
/// </summary>
public sealed record ParkProjectCopyResult
{
    private ParkProjectCopyResult(int tests, int baselines, int packages, Answer? refusal)
    {
        Tests = tests;
        Baselines = baselines;
        Packages = packages;
        Refusal = refusal;
    }

    /// <summary>
    /// The parked tests copied: <c>parked/*.cs</c>.
    /// </summary>
    public int Tests { get; }

    /// <summary>
    /// The baselines copied: <c>parked/*.verified.png</c> and <c>parked/*.tree.verified.yml</c>.
    /// </summary>
    public int Baselines { get; }

    /// <summary>
    /// The packages of the folder sources copied.
    /// </summary>
    public int Packages { get; }

    /// <summary>
    /// The usage answer the copy was refused with: the one of
    /// <see cref="ParkProjectGuard.Check(string)"/>, a build folder that is there, lies through
    /// a link or under a file of the build, or
    /// <c>test project refused: could not be copied</c>; null when the project was copied.
    /// On a refusal nothing of the copy is
    /// left: the copy removed every file and folder it made, the build folder is not its
    /// own, and a folder that was there before is left as it was.
    /// </summary>
    public Answer? Refusal { get; }

    /// <summary>
    /// Tells whether the project was copied.
    /// </summary>
    public bool IsCopied => Refusal is null;

    /// <summary>
    /// The answer when the project was copied.
    /// </summary>
    /// <param name="tests">The parked tests copied.</param>
    /// <param name="baselines">The baselines copied.</param>
    /// <param name="packages">The packages copied.</param>
    /// <returns>The answer of the copy.</returns>
    public static ParkProjectCopyResult Copied(int tests, int baselines, int packages) =>
        new(tests, baselines, packages, refusal: null);

    /// <summary>
    /// The answer when the project was refused.
    /// </summary>
    /// <param name="refusal">The usage answer.</param>
    /// <returns>The answer of the copy.</returns>
    public static ParkProjectCopyResult Refused(Answer refusal)
    {
        ArgumentNullException.ThrowIfNull(refusal);
        return new ParkProjectCopyResult(0, 0, 0, refusal);
    }
}
