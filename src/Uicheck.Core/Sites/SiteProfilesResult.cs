namespace Uicheck.Core.Sites;

/// <summary>
/// The answer of the reader of the file of the sites: the profiles of the sites, or the
/// one line that says why the file did not load (decision 0002 B4).
/// </summary>
public sealed record SiteProfilesResult
{
    private SiteProfilesResult(SiteProfiles? profiles, string? error)
    {
        Profiles = profiles;
        Error = error;
    }

    /// <summary>
    /// The profiles of the sites; null when the file did not load.
    /// </summary>
    public SiteProfiles? Profiles { get; }

    /// <summary>
    /// The line the caller prints when the file did not load; null when it loaded.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// Tells whether the file of the sites loaded.
    /// </summary>
    public bool IsLoaded => Profiles is not null;

    /// <summary>
    /// The answer of a file that loaded.
    /// </summary>
    /// <param name="profiles">The profiles of the sites.</param>
    /// <returns>The answer of the reader.</returns>
    public static SiteProfilesResult Loaded(SiteProfiles profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        return new SiteProfilesResult(profiles: profiles, error: null);
    }

    /// <summary>
    /// The answer of a file that did not load.
    /// </summary>
    /// <param name="error">The line the caller prints.</param>
    /// <returns>The answer of the reader.</returns>
    public static SiteProfilesResult Failed(string error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new SiteProfilesResult(profiles: null, error: error);
    }
}
