using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The browser of the host makes a plain context but fails to make the context of a
/// session: the options of the session, its state of the login, are what the browser
/// refused. A context that only takes too long is a timeout, never this refusal. The text
/// of the failure of Playwright never reaches an answer.
/// </summary>
internal sealed class StateRefusedException : PlaywrightException
{
    /// <summary>
    /// Starts the failure of a state of the login that the browser refused.
    /// </summary>
    /// <param name="site">The name of the site, when the host knows it.</param>
    public StateRefusedException(string? site)
        : base("the browser refused the state of the login") => Site = site;

    /// <summary>
    /// The name of the site, when the host knows it: null otherwise.
    /// </summary>
    public string? Site { get; }
}
