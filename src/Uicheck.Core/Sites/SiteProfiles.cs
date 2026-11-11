namespace Uicheck.Core.Sites;

/// <summary>
/// The profiles of the sites of the user: the file of the sites, by name (decision 0002
/// B4).
/// </summary>
public sealed record SiteProfiles
{
    /// <summary>
    /// The sites without a profile.
    /// </summary>
    public SiteProfiles()
        : this(new Dictionary<string, SiteProfile>(StringComparer.Ordinal))
    {
    }

    /// <summary>
    /// The sites with their profiles.
    /// </summary>
    /// <param name="byName">The profiles of the sites, by name of the site.</param>
    public SiteProfiles(IReadOnlyDictionary<string, SiteProfile> byName)
    {
        ArgumentNullException.ThrowIfNull(byName);
        ByName = byName;
    }

    /// <summary>
    /// The profiles of the sites, by name of the site.
    /// </summary>
    public IReadOnlyDictionary<string, SiteProfile> ByName { get; }

    /// <summary>
    /// The profile of the site with that name, or null when the site has none.
    /// </summary>
    /// <param name="name">The name of the site.</param>
    /// <returns>The profile of the site, or null when there is none.</returns>
    public SiteProfile? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return ByName.TryGetValue(name, out SiteProfile? profile) ? profile : null;
    }

    /// <summary>
    /// Reads the profiles of the file of the sites. The file is strict: a property that
    /// the tool does not know is an error, so that a name that is wrong does not pass
    /// unnoticed.
    /// </summary>
    /// <param name="path">The path of the file of the sites.</param>
    /// <returns>
    /// The answer: the profiles of the sites, or the line the caller prints when the file
    /// did not load.
    /// </returns>
    public static SiteProfilesResult Load(string path) => SiteProfileReader.Read(path);
}
