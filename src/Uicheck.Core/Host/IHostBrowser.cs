using Microsoft.Playwright;

namespace Uicheck.Core.Host;

/// <summary>
/// The browser of the host: one Chromium for all the sessions of a site (decision 0002
/// B1, B14). The browser of the host lives in its own namespace, and the host holds it
/// through this contract.
/// </summary>
[CLSCompliant(false)]
public interface IHostBrowser : IDisposable
{
    /// <summary>
    /// The generation of the browser: it grows every time the browser is launched again.
    /// </summary>
    int Generation { get; }

    /// <summary>
    /// Tells whether the browser is there and connected.
    /// </summary>
    bool IsAlive { get; }

    /// <summary>
    /// Makes sure that the browser is there: it starts it when it is not. A browser that
    /// is not installed throws: the caller says so in its answer.
    /// </summary>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>True when the browser is there.</returns>
    Task<bool> EnsureAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Launches the browser again: the old one is gone, and the new one gets a new
    /// generation. A browser that is not installed throws: the caller says so in its
    /// answer.
    /// </summary>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>True when the browser is there.</returns>
    Task<bool> RestartAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Launches the browser again unless it was launched again since the caller saw it: a
    /// browser of another generation that is alive is the new one already.
    /// </summary>
    /// <param name="seen">The generation the caller saw when it found the browser gone.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>True when the browser is there.</returns>
    async Task<bool> RestartAsync(int seen, CancellationToken cancellationToken) =>
        (Generation != seen && IsAlive) || await RestartAsync(cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Asks the browser for a plain context, closed at once, when a command failed in its
    /// page for no reason the failure tells: a browser whose driver makes none goes with
    /// that driver, and the next command launches both again. A browser without a driver
    /// of its own has nothing to check.
    /// </summary>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>True when the browser is there and makes a context.</returns>
    Task<bool> CheckDriverAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    /// <summary>
    /// Makes a context of the browser: the context of a session gets the state of the
    /// login of the user.
    /// </summary>
    /// <param name="options">The options of the context.</param>
    /// <returns>The context of the browser.</returns>
    Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options);
}
