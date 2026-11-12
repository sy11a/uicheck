using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The browser of the host: one Chromium for all the sessions of a site (decision 0002
/// B1, B14). It starts when the first command of the browser asks for it, and it is
/// launched again when it dies.
/// </summary>
public sealed class HostBrowser : IHostBrowser
{
    private readonly SiteProfile? _profile;
    private readonly Lock _gate = new();
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private int _generation;
    private bool _disposed;

    /// <summary>
    /// Starts the browser of a host. The browser itself starts later.
    /// </summary>
    /// <param name="profile">The profile of the site: it holds the channel of the browser.</param>
    public HostBrowser(SiteProfile? profile) => _profile = profile;

    /// <inheritdoc/>
    public int Generation => Volatile.Read(ref _generation);

    /// <inheritdoc/>
    public bool IsAlive
    {
        get
        {
            lock (_gate)
            {
                return _browser is { } browser && browser.IsConnected;
            }
        }
    }

    /// <inheritdoc/>
    public async Task<bool> EnsureAsync(CancellationToken cancellationToken)
    {
        if (IsAlive)
        {
            return true;
        }

        return await LaunchAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<bool> RestartAsync(CancellationToken cancellationToken)
    {
        await CloseAsync().ConfigureAwait(false);
        return await LaunchAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    [CLSCompliant(false)]
    public async Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        IBrowser? browser;
        lock (_gate)
        {
            browser = _browser;
        }

        if (browser is null)
        {
            throw new PlaywrightException("the browser of the host is not there");
        }

        return await browser.NewContextAsync(options).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        Close();
    }

    // Starts the browser: Playwright comes up, and Chromium comes up with it.
    private async Task<bool> LaunchAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IPlaywright? playwright = null;
        try
        {
            playwright = await Playwright.CreateAsync().ConfigureAwait(false);
            BrowserTypeLaunchOptions options = new() { Headless = true };
            if (_profile?.Channel is { } channel)
            {
                options.Channel = channel;
            }

            IBrowser browser = await playwright.Chromium.LaunchAsync(options).ConfigureAwait(false);
            browser.Disconnected += (_, _) => MarkDead();

            lock (_gate)
            {
                if (_disposed)
                {
                    // The host left while the browser came up: the browser goes away.
                    playwright.Dispose();
                    return false;
                }

                _playwright = playwright;
                _browser = browser;
                _ = Interlocked.Increment(ref _generation);
            }

            return true;
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The browser of Playwright is not there: the answer of the caller says so.
            playwright?.Dispose();
            if (SiteLogin.IsBrowserMissing(exception))
            {
                // The browser is not installed: the caller says so in its answer.
                throw;
            }

            return false;
        }
    }

    // The browser died: the next command starts it again.
    private void MarkDead()
    {
        lock (_gate)
        {
            _browser = null;
        }
    }

    // Closes the browser: a browser that is gone already is no failure.
    private async Task CloseAsync()
    {
        IBrowser? browser;
        lock (_gate)
        {
            browser = _browser;
            _browser = null;
        }

        if (browser is null)
        {
            return;
        }

        try
        {
            await browser.CloseAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The browser is gone already.
        }
    }

    // Closes the browser when the host leaves: the browser of Playwright goes with it.
    private void Close()
    {
        IPlaywright? playwright;
        lock (_gate)
        {
            _browser = null;
            playwright = _playwright;
            _playwright = null;
        }

        // The driver of Playwright takes the browser with it.
        playwright?.Dispose();
    }
}
