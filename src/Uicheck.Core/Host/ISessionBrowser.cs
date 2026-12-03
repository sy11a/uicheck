using Microsoft.Playwright;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Host;

/// <summary>
/// The browser of one session: its own context and its own page. The
/// browser of a session lives in its own namespace, and the session holds it through this
/// contract.
/// </summary>
[CLSCompliant(false)]
public interface ISessionBrowser : IDisposable
{
    /// <summary>
    /// The context of the browser of the session: null until it is made.
    /// </summary>
    IBrowserContext? Context { get; }

    /// <summary>
    /// The page of the session: null until it is made.
    /// </summary>
    IPage? Page { get; }

    /// <summary>
    /// The frame the commands of the session address: the current frame of the page of the
    /// session, or its main frame; null until the page is made. A browser without frames of its
    /// own addresses the main frame.
    /// </summary>
    IFrame? Frame => Page?.MainFrame;

    /// <summary>
    /// The requests and the responses the page saw since the last mark.
    /// </summary>
    IReadOnlyList<NetEntry> Net { get; }

    /// <summary>
    /// The errors of the console and the errors of the page since the last mark.
    /// </summary>
    IReadOnlyList<ErrorEntry> Errors { get; }

    /// <summary>
    /// Tells whether the page of the session is gone: a closed page and a crashed page
    /// are both gone.
    /// </summary>
    bool IsDead { get; }

    /// <summary>
    /// The generation of the browser of the host the context of the session was made in
    /// (see <see cref="IHostBrowser.Generation"/>): zero until the context is made. A
    /// generation older than the one of the host means that the browser of the host was
    /// launched again since, and the context went with the old one.
    /// </summary>
    int Generation { get; }

    /// <summary>
    /// Notes that the page of the session is gone: the next command starts it again.
    /// </summary>
    void MarkDead();

    /// <summary>
    /// Empties the tables of the session: the net table and the errors go away with the
    /// mark.
    /// </summary>
    void Reset();

    /// <summary>
    /// The answer of a command while the current tab of the session is gone and other tabs are
    /// open; null when the commands may run. A browser without tabs has none.
    /// </summary>
    /// <returns>The answer; null when the commands may run.</returns>
    Answer? CurrentClosed() => null;

    /// <summary>
    /// Takes the browser out of its session and closes it. The close holds the queue of the
    /// host: it is waited for a short time only, or until the token stops the wait, and goes
    /// on alone after it. A browser without a close of its own is disposed.
    /// </summary>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The task of the close.</returns>
    Task CloseAsync(CancellationToken cancellationToken)
    {
        Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Makes the context and the page of the session: the context gets the state of the
    /// login of the user.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="paths">The paths of the state of the site.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>
    /// Null when the page is there; the answer of the caller when the state of the login
    /// may not be used.
    /// </returns>
    Task<Answer?> OpenAsync(SiteProfile profile, HostPaths paths, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the last URL of the session again: the browser came back, and the page
    /// starts where it was.
    /// </summary>
    /// <param name="url">The URL to open.</param>
    /// <param name="timeout">The time the page may take to come.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>True when the page is there again.</returns>
    Task<bool> ReopenAsync(Uri url, TimeSpan timeout, CancellationToken cancellationToken);
}
