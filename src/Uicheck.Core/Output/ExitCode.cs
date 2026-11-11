namespace Uicheck.Core.Output;

/// <summary>
/// The exit codes of the tool (decision 0002 B2): 0 ok, 1 check false, 2 usage,
/// 3 site or host unavailable, 4 timeout or busy.
/// </summary>
public enum ExitCode
{
    /// <summary>
    /// The command did what it was asked.
    /// </summary>
    Ok = 0,

    /// <summary>
    /// A value differs, or an error was found.
    /// </summary>
    CheckFalse = 1,

    /// <summary>
    /// The command line was wrong.
    /// </summary>
    Usage = 2,

    /// <summary>
    /// The site or the host is not available; a lost login counts too.
    /// </summary>
    Unavailable = 3,

    /// <summary>
    /// The command timed out, or the host was busy.
    /// </summary>
    Timeout = 4,
}
