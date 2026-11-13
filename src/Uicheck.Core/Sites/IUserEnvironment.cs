namespace Uicheck.Core.Sites;

/// <summary>
/// The environment of the user that the directories of the tool come from: the variables
/// and the folders of the user. The core does not ask the process about itself: the layer
/// that owns the process gives it (decision 0002 B4).
/// </summary>
public interface IUserEnvironment
{
    /// <summary>
    /// The application data of the user (Windows); empty when there is none.
    /// </summary>
    string ApplicationData { get; }

    /// <summary>
    /// The local application data of the user (Windows); empty when there is none.
    /// </summary>
    string LocalApplicationData { get; }

    /// <summary>
    /// The value of an environment variable of the process.
    /// </summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>The value; null when the variable is not set.</returns>
    string? Variable(string name);
}
