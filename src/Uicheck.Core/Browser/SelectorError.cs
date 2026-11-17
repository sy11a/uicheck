using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// Tells a selector the browser refuses to parse apart from a site or a browser that is not
/// there (issue #138): a refused selector is the address of the agent, exit 2, never exit 3.
/// </summary>
internal static class SelectorError
{
    // The words of the selector parser of Playwright (its InvalidSelectorError and the
    // unknown engine). The message is never shown: it holds the selector, and a selector of a
    // reference holds page text. A page that makes a call fail with such words gets exit 2
    // instead of exit 3, and no text of it reaches the answer.
    private static readonly string[] _markers =
    [
        "while parsing selector",
        "while parsing css selector",
        "Malformed selector",
        "Unknown engine",
        "selector cannot be first",
        "is only allowed as the first selector token",
        "is not a valid selector",
    ];

    /// <summary>
    /// Tells whether the browser refused the selector of a call: a failure of Playwright
    /// (not a timeout) whose message is one of its selector parser.
    /// </summary>
    /// <param name="exception">The failure of the call.</param>
    /// <returns>True when the selector is invalid.</returns>
    public static bool IsInvalidSelector(Exception exception)
    {
        if (exception is (not PlaywrightException) or TimeoutException)
        {
            return false;
        }

        string message = exception.Message;
        foreach (string marker in _markers)
        {
            if (message.Contains(marker, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
