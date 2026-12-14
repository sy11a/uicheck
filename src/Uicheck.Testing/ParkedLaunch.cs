using Microsoft.Playwright;
using Uicheck.Core.Browser;

namespace Uicheck.Testing;

// What a parked test adds to the launch options Playwright gives it: Chromium without the variables of the desktop
// (as the host launches it), and the Chrome of the system where the bundled Chromium is missing on this machine.
internal static class ParkedLaunch
{
    internal static void Apply(BrowserTypeLaunchOptions launch)
    {
        BrowserDesktop.Apply(launch, Environment.GetEnvironmentVariables());
        launch.Channel ??= BundledBrowser.Channel;
    }
}
