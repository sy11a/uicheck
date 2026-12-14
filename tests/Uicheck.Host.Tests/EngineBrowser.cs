using Microsoft.Playwright;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Host.Tests;

// A headless Chromium of Playwright for the tests of one class, as the host launches it (headless, the channel of the
// driver): it gives new pages, and closes with the class.
public sealed class EngineBrowser : IAsyncLifetime
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    // A new page of a new context of the browser.
    public async Task<IPage> NewPageAsync()
    {
        IBrowser browser = _browser ?? throw new InvalidOperationException("the browser is not started");
        IPage page = await browser.NewPageAsync();
        return page;
    }

    public async ValueTask InitializeAsync()
    {
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true, Channel = BundledBrowser.Channel });
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.CloseAsync();
        }

        _playwright?.Dispose();
    }
}
