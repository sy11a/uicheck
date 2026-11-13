namespace Uicheck.Core.Park;

/// <summary>
/// The arguments of the park command, as the command line gave them and the profile of the
/// site holds them. Every text here is a user argument: it reaches an answer only through
/// <see cref="Output.PageText.Path"/> or the check of a name.
/// </summary>
public sealed class ParkArguments
{
    /// <summary>
    /// The name of the site.
    /// </summary>
    public required string Site { get; init; }

    /// <summary>
    /// The directory of the park from the profile of the site; null when it names none.
    /// </summary>
    public string? ParkDir { get; init; }

    /// <summary>
    /// The state directory of the site.
    /// </summary>
    public required string StateDirectory { get; init; }

    /// <summary>
    /// The proof that a directory of the park belongs to the user that runs now (decision
    /// 0002 B4); null leaves the guard to the mode of the directory. The layer that owns the
    /// process gives it: the core does not ask the process about itself.
    /// </summary>
    [CLSCompliant(false)]
    public Host.IStateDirectoryOwner? Owner { get; init; }

    /// <summary>
    /// The path of the journal; empty when the command line named a journal the command
    /// does not read.
    /// </summary>
    public required string JournalPath { get; init; }

    /// <summary>
    /// The journal as the command line named it: a session name or a path.
    /// </summary>
    public required string Journal { get; init; }

    /// <summary>
    /// The range of the steps, <c>a-b</c>; null for every step.
    /// </summary>
    public string? Steps { get; init; }

    /// <summary>
    /// The name of the test.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The numbers of the tree steps whose tree is asserted.
    /// </summary>
    public IReadOnlyList<int> TreeAsserts { get; init; } = [];

    /// <summary>
    /// The numbers of the shot steps whose picture is asserted.
    /// </summary>
    public IReadOnlyList<int> ShotAsserts { get; init; } = [];

    /// <summary>
    /// The layer of the site; null when the site has none or the layer knows no category.
    /// </summary>
    public IParkLayer? Layer { get; init; }

    /// <summary>
    /// The version of the tool.
    /// </summary>
    public required string Version { get; init; }
}
