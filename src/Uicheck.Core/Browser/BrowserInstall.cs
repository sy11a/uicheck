using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The install of the browser of the tool: the Playwright driver beside the executable
/// downloads Chromium, or skips the download when it is already there. The command runs
/// in the client itself: no host, no browser session, and no timeout of ours around a
/// download.
/// </summary>
public static class BrowserInstall
{
    /// <summary>
    /// The line of a driver that installed the browser.
    /// </summary>
    public const string Installed = "browsers installed: chromium";

    /// <summary>
    /// The line of a driver that threw: it could not start, or it failed on the way.
    /// </summary>
    public const string DriverError = "browser install failed: driver error";

    /// <summary>
    /// Installs Chromium through the Playwright driver that ships with the tool.
    /// </summary>
    /// <returns>The answer of the install.</returns>
    public static Answer Run() => Run(arguments => Microsoft.Playwright.Program.Main(arguments));

    /// <summary>
    /// Installs Chromium through the given driver.
    /// </summary>
    /// <param name="driver">The driver: it takes the arguments and returns its exit code.</param>
    /// <returns>The answer of the install.</returns>
    public static Answer Run(Func<string[], int> driver)
    {
        ArgumentNullException.ThrowIfNull(driver);

        int exit;
        try
        {
            exit = driver(["install", "chromium"]);
        }
#pragma warning disable CA1031 // Any failure of the driver is one answer; the reason never reaches the console.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new Answer(DriverError, ExitCode.Unavailable);
        }

        return exit is 0
            ? new Answer(Installed, ExitCode.Ok)
            : new Answer(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"browser install failed: driver exit {exit}; check the network or HTTPS_PROXY, then run it again"),
                ExitCode.Unavailable);
    }
}
