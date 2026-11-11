namespace Uicheck.Core.Sites;

/// <summary>
/// The state of the login of a site, read for use: the file with the cookies of the user,
/// or the reason why it may not be used (decision 0002 B4).
/// </summary>
public sealed record StorageStateUse
{
    private StorageStateUse(StorageStateStatus status, string? json, string? message)
    {
        Status = status;
        Json = json;
        Message = message;
    }

    /// <summary>
    /// Whether the state of the login is there, is not there, or may not be used.
    /// </summary>
    public StorageStateStatus Status { get; }

    /// <summary>
    /// The state of the login, as JSON; null when there is none to use.
    /// </summary>
    public string? Json { get; }

    /// <summary>
    /// The line the caller prints when the state of the login may not be used; null
    /// otherwise.
    /// </summary>
    public string? Message { get; }

    /// <summary>
    /// The answer of a site that was never signed in to.
    /// </summary>
    public static StorageStateUse None { get; } = new(StorageStateStatus.None, json: null, message: null);

    /// <summary>
    /// The answer of a file that another user may read: it is not used at all.
    /// </summary>
    /// <param name="path">The path of the file with the state of the login.</param>
    /// <returns>The answer of the reader.</returns>
    public static StorageStateUse Refused(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return new StorageStateUse(
            StorageStateStatus.Refused,
            json: null,
            message: "storage state is not owner-only: " + path);
    }

    /// <summary>
    /// The answer of a file that belongs to the user alone.
    /// </summary>
    /// <param name="json">The state of the login, as JSON.</param>
    /// <returns>The answer of the reader.</returns>
    public static StorageStateUse Ready(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return new StorageStateUse(StorageStateStatus.Ready, json, message: null);
    }
}
