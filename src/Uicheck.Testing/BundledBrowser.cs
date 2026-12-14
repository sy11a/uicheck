namespace Uicheck.Testing;

// Whether the Chromium that Playwright downloads is on this machine. Test support only, pure file system, no type of
// Playwright. Where it is missing (a machine whose TLS chain stops `install-browsers`) the tests sign in and launch
// with the Chrome of the system instead (channel "chrome"). The source file is linked into the test projects that do
// not reference Uicheck.Testing; the ones that do reach it through InternalsVisibleTo.
internal static class BundledBrowser
{
    // The channel to give a profile or a launch: null (the bundled Chromium) when it is there, "chrome" when not.
    internal static string? Channel { get; } = IsMissing() ? "chrome" : null;

    // The one diagnostic line of the choice.
    internal static string Describe()
    {
        return Channel is null
            ? "browser: bundled chromium (" + BrowsersRoot() + ")"
            : "browser: system chrome (bundled chromium missing under " + BrowsersRoot() + ")";
    }

    // The part of a sites.json profile that names the channel: ", \"channel\": \"chrome\"" or nothing.
    internal static string ChannelJson() => Channel is { } channel ? ", \"channel\": \"" + channel + "\"" : string.Empty;

    // True when no chromium-* directory under the browsers root holds the executable of this platform (a missing root,
    // an unreadable directory and a layout this does not know all read as missing).
    internal static bool IsMissing()
    {
        string root = BrowsersRoot();
        string executable = ExecutableName();
        try
        {
            if (!Directory.Exists(root))
            {
                return true;
            }

            foreach (string directory in Directory.EnumerateDirectories(root, "chromium-*"))
            {
                // chromium-<build>/chrome-<platform>/<executable>; macOS nests the executable in an app bundle.
                foreach (string platform in Directory.EnumerateDirectories(directory))
                {
                    if (Directory.EnumerateFiles(platform, executable, SearchOption.AllDirectories).Any())
                    {
                        return false;
                    }
                }
            }
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }

        return true;
    }

    // The file name of the bundled Chromium of this platform.
    private static string ExecutableName()
    {
        if (OperatingSystem.IsWindows())
        {
            return "chrome.exe";
        }

        return OperatingSystem.IsMacOS() ? "Chromium" : "chrome";
    }

    // The browsers root as Playwright finds it: PLAYWRIGHT_BROWSERS_PATH, else the cache of the platform.
    internal static string BrowsersRoot()
    {
        if (Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH") is { Length: > 0 } set)
        {
            return set;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ms-playwright");
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return OperatingSystem.IsMacOS()
            ? Path.Combine(home, "Library", "Caches", "ms-playwright")
            : Path.Combine(home, ".cache", "ms-playwright");
    }
}
