namespace Uicheck.Core.Browser;

/// <summary>
/// The driver of Playwright refused the selector of the check of a frame: the engine of the check
/// (<see cref="FrameReach"/>) is not registered with it, so no frame can be checked, now or on a
/// later look. It is no failure of the browser that a look again could clear, so no lookup waits
/// on it: the command answers <c>command failed: &lt;name&gt;</c> (exit 3) at once, and no frame
/// is read. The text of the failure of Playwright never reaches an answer.
/// </summary>
public sealed class FrameCheckException : Exception
{
    /// <summary>
    /// Starts the failure of a check of a frame that the driver refused.
    /// </summary>
    public FrameCheckException()
        : base("the driver refused the check of a frame: its engine is not registered")
    {
    }

    /// <summary>
    /// Starts the failure of a check of a frame that the driver refused.
    /// </summary>
    /// <param name="message">The message.</param>
    public FrameCheckException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Starts the failure of a check of a frame that the driver refused, with the failure of the
    /// driver.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The failure of the driver.</param>
    public FrameCheckException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
