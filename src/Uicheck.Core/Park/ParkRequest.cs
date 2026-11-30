namespace Uicheck.Core.Park;

/// <summary>
/// What a parked test is written from: the site, the name of the test, the selected steps
/// of the journal and the steps whose tree or picture is asserted.
/// </summary>
public sealed class ParkRequest
{
    /// <summary>
    /// Starts the request of a parked test.
    /// </summary>
    /// <param name="site">The name of the site.</param>
    /// <param name="name">The name of the test: the class, the method and the file.</param>
    /// <param name="steps">The selected steps of the journal, with their numbers.</param>
    /// <param name="treeAsserts">The numbers of the tree steps whose tree is asserted.</param>
    /// <param name="shotAsserts">The numbers of the shot steps whose picture is asserted.</param>
    /// <param name="category">The category of the test.</param>
    /// <param name="version">The version of the tool.</param>
    public ParkRequest(
        string site,
        string name,
        IEnumerable<ParkStep> steps,
        IEnumerable<int> treeAsserts,
        IEnumerable<int> shotAsserts,
        string category,
        string version)
        : this(site, name, steps, treeAsserts, shotAsserts, category, version, journal: null)
    {
    }

    /// <summary>
    /// Starts the request of a parked test from a range of a journal.
    /// </summary>
    /// <param name="site">The name of the site.</param>
    /// <param name="name">The name of the test: the class, the method and the file.</param>
    /// <param name="steps">The selected steps of the journal, with their numbers.</param>
    /// <param name="treeAsserts">The numbers of the tree steps whose tree is asserted.</param>
    /// <param name="shotAsserts">The numbers of the shot steps whose picture is asserted.</param>
    /// <param name="category">The category of the test.</param>
    /// <param name="version">The version of the tool.</param>
    /// <param name="journal">The whole journal the steps were selected from; null when the
    /// steps are the whole journal.</param>
    public ParkRequest(
        string site,
        string name,
        IEnumerable<ParkStep> steps,
        IEnumerable<int> treeAsserts,
        IEnumerable<int> shotAsserts,
        string category,
        string version,
        IEnumerable<ParkStep>? journal)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(treeAsserts);
        ArgumentNullException.ThrowIfNull(shotAsserts);
        ArgumentNullException.ThrowIfNull(category);
        ArgumentNullException.ThrowIfNull(version);

        Site = site;
        Name = name;
        Steps = Array.AsReadOnly(steps.ToArray());
        Journal = journal is null ? Steps : Array.AsReadOnly(journal.ToArray());
        TreeAsserts = Array.AsReadOnly(treeAsserts.Distinct().Order().ToArray());
        ShotAsserts = Array.AsReadOnly(shotAsserts.Distinct().Order().ToArray());
        Category = category;
        Version = version;
    }

    /// <summary>
    /// The name of the site.
    /// </summary>
    public string Site { get; }

    /// <summary>
    /// The name of the test: the class, the method (with <c>Async</c>) and the file.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The selected steps of the journal, with their numbers.
    /// </summary>
    public IReadOnlyList<ParkStep> Steps { get; }

    /// <summary>
    /// The whole journal the steps were selected from: the rule of the net step looks at the
    /// steps before the range in it. The steps themselves when no journal was given.
    /// </summary>
    public IReadOnlyList<ParkStep> Journal { get; }

    /// <summary>
    /// The numbers of the tree steps whose tree is asserted.
    /// </summary>
    public IReadOnlyList<int> TreeAsserts { get; }

    /// <summary>
    /// The numbers of the shot steps whose picture is asserted.
    /// </summary>
    public IReadOnlyList<int> ShotAsserts { get; }

    /// <summary>
    /// The category of the test; the name of the site takes its place when it is no plain word.
    /// </summary>
    public string Category { get; }

    /// <summary>
    /// The version of the tool; <c>unknown</c> takes its place when it is no plain version.
    /// </summary>
    public string Version { get; }
}
