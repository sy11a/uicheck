using System.ComponentModel;
using System.Globalization;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The install of the browser of the tool: the Playwright driver beside the executable
/// downloads Chromium, or skips the download when it is already there. The command runs
/// in the client itself: no host, no browser session, and no timeout of ours around a
/// download. It is a command of the operator: the driver reads the environment, so a
/// variable that moves the driver or a download, loads code into node or weakens its https
/// refuses the install, the driver gets only the variables of <see cref="IsDriverVariable"/>,
/// and the mirror of the download is an option of the command line, never a variable.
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
    /// The line of an environment that moves the driver or the download, loads code into node
    /// or weakens the https of node.
    /// </summary>
    public const string Refused =
        "browser install refused: unset PLAYWRIGHT_*DOWNLOAD_HOST (and its npm_config_ and npm_package_config_ forms), " +
        "PLAYWRIGHT_DRIVER_SEARCH_PATH, PLAYWRIGHT_NODEJS_PATH, NODE_OPTIONS, NODE_PATH, NODE_TLS_REJECT_UNAUTHORIZED, " +
        "NODE_EXTRA_CA_CERTS, NODE_USE_SYSTEM_CA, SSL_CERT_FILE, SSL_CERT_DIR, OPENSSL_CONF, OPENSSL_MODULES, " +
        "INIT_CWD and the npm forms of PLAYWRIGHT_BROWSERS_PATH";

    /// <summary>
    /// The line of a mirror that is no https address. The value is never echoed.
    /// </summary>
    public const string BadDownloadHost = "bad download host: use --download-host https://<host>";

    /// <summary>
    /// The line of a <see cref="BrowsersPathVariable"/> that is empty after trimming or not a full
    /// path: the driver would resolve it against another folder than the run does. The value is
    /// never echoed.
    /// </summary>
    public const string BadBrowsersPath = "browsers path must be a full path";

    /// <summary>
    /// The variable of the folder of the browsers: the driver installs there, and uicheck looks
    /// there at run time; unset, both use the cache folder of the platform.
    /// </summary>
    public const string BrowsersPathVariable = "PLAYWRIGHT_BROWSERS_PATH";

    /// <summary>
    /// The variable of the mirror the driver downloads from: set only from
    /// <c>--download-host</c>, for the driver; in the environment of the command it refuses the
    /// install like any other mirror.
    /// </summary>
    public const string DownloadHostVariable = "PLAYWRIGHT_DOWNLOAD_HOST";

    // The prefixes of the npm forms of a variable: the driver reads a variable of Playwright
    // through getFromENV, which falls back to npm_config_<name> and npm_package_config_<name>
    // in lower case.
    private const string NpmConfigPrefix = "npm_config_";
    private const string NpmPackageConfigPrefix = "npm_package_config_";

    // The prefix and the suffix of a variable of a mirror.
    private const string PlaywrightPrefix = "PLAYWRIGHT_";
    private const string DownloadHostSuffix = "DOWNLOAD_HOST";

    // The variables that refuse the install by their name: they move the driver or node, load
    // code into node (NODE_PATH is a fallback of require; OPENSSL_CONF and OPENSSL_MODULES load
    // a provider of OpenSSL), or undo the https of a mirror (NODE_TLS_REJECT_UNAUTHORIZED,
    // NODE_EXTRA_CA_CERTS, NODE_USE_SYSTEM_CA with SSL_CERT_FILE or SSL_CERT_DIR). The two
    // PLAYWRIGHT_ names are read by the launcher of .NET only, never through npm. The npm forms
    // of PLAYWRIGHT_BROWSERS_PATH and INIT_CWD (against which getFromENV resolves a relative
    // folder) move the browsers for the driver of the host at run time, which gets the whole
    // environment, while the install drops them: install and run would look in two folders.
    private static readonly string[] _refusedVariables =
    [
        "PLAYWRIGHT_DRIVER_SEARCH_PATH", "PLAYWRIGHT_NODEJS_PATH", "NODE_OPTIONS", "NODE_PATH",
        "NODE_TLS_REJECT_UNAUTHORIZED", "NODE_EXTRA_CA_CERTS", "NODE_USE_SYSTEM_CA", "SSL_CERT_FILE", "SSL_CERT_DIR",
        "OPENSSL_CONF", "OPENSSL_MODULES", "INIT_CWD", NpmConfigPrefix + "playwright_browsers_path",
        NpmPackageConfigPrefix + "playwright_browsers_path",
    ];

    // The mirrors the driver reads (coreBundle.js, _downloadURLs): the per-browser ones the
    // Playwright documentation names, then PLAYWRIGHT_DOWNLOAD_HOST. A lookup is asked about
    // each, in its plain and its npm forms; a list of names is checked for the whole family.
    private static readonly string[] _knownDownloadHosts =
    [
        "PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST", "PLAYWRIGHT_FIREFOX_DOWNLOAD_HOST", "PLAYWRIGHT_WEBKIT_DOWNLOAD_HOST",
        DownloadHostVariable,
    ];

    // The variables the driver gets: where node finds its programs, the home and the folders
    // of the user and of the system (Windows: SystemRoot, the AppData folders) where the
    // browsers go and where the download is unpacked, where the browsers go when the operator
    // says so, and the proxies (their tunnel still checks the certificate of the mirror).
    // Nothing else reaches the driver; PLAYWRIGHT_DOWNLOAD_HOST only from --download-host.
    private static readonly string[] _driverVariables =
    [
        "PATH", "HOME", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "SystemRoot", "TEMP", "TMP", "TMPDIR",
        "XDG_CACHE_HOME", "PLAYWRIGHT_BROWSERS_PATH", "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY",
    ];

    /// <summary>
    /// Tells whether a variable of the environment refuses the install: one that moves the
    /// driver or node, loads code into node or weakens its https, or a mirror of the form
    /// <c>PLAYWRIGHT_*DOWNLOAD_HOST</c>, <see cref="DownloadHostVariable"/> too, plain or in its
    /// npm forms (<c>npm_config_</c>, <c>npm_package_config_</c>). Names are compared without
    /// case: Windows and its node read the environment so.
    /// </summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>True when the variable refuses the install.</returns>
    public static bool IsRefusedVariable(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _refusedVariables.Any(refused => string.Equals(refused, name, StringComparison.OrdinalIgnoreCase)) ||
            IsDownloadHost(WithoutNpmPrefix(name));
    }

    /// <summary>
    /// Tells whether a variable of the environment reaches the driver: the command removes
    /// every other one before it starts the driver. Names are compared without case.
    /// </summary>
    /// <param name="name">The name of the variable.</param>
    /// <returns>True when the driver gets the variable.</returns>
    public static bool IsDriverVariable(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _driverVariables.Any(kept => string.Equals(kept, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Tells whether a value of <see cref="BrowsersPathVariable"/> names the same folder for the
    /// install and for the run: a full path, or <c>0</c> (the browsers inside the package, for
    /// both). An empty value after trimming or a relative one is not: the driver resolves it
    /// against its own folder.
    /// </summary>
    /// <param name="value">The value of the variable.</param>
    /// <returns>True when the install may use the value.</returns>
    public static bool IsFullBrowsersPath(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value is "0" || (!string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value));
    }

    /// <summary>
    /// Runs the Playwright driver that ships with the tool, with the given arguments.
    /// </summary>
    /// <param name="arguments">The arguments of the driver.</param>
    /// <returns>The exit code of the driver.</returns>
    public static int PlaywrightDriver(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return Microsoft.Playwright.Program.Main([.. arguments]);
    }

    /// <summary>
    /// Installs Chromium through the given driver, after the check of the environment and of
    /// the mirror. A lookup cannot list the names: it is asked about the refused variables and
    /// the known mirrors, each plain and in its npm forms, and about the folder of the browsers;
    /// <see cref="RunInEnvironment(IEnumerable{string}, string?, string?, Func{string[], int})"/>
    /// checks every name.
    /// </summary>
    /// <param name="environment">The variables of the environment.</param>
    /// <param name="downloadHost">The mirror of <c>--download-host</c>; null when the command line gave none.</param>
    /// <param name="driver">The driver: it takes the arguments and returns its exit code.</param>
    /// <returns>The answer of the install.</returns>
    public static Answer Run(Func<string, string?> environment, string? downloadHost, Func<string[], int> driver)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(driver);

        IEnumerable<string> hosts = _knownDownloadHosts.SelectMany(host =>
            new[] { host, NpmConfigPrefix + LowerCase(host), NpmPackageConfigPrefix + LowerCase(host) });
        string[] present = [.. _refusedVariables.Concat(hosts).Where(name => environment(name) is not null)];
        return RunInEnvironment(present, environment(BrowsersPathVariable), downloadHost, driver);
    }

    /// <summary>
    /// Installs Chromium through the given driver, after the check of every name of the
    /// environment (<see cref="IsRefusedVariable"/>, whatever the value, an empty one too) and
    /// of the mirror; the folder of the browsers is not checked.
    /// </summary>
    /// <param name="variableNames">The names of the variables of the environment.</param>
    /// <param name="downloadHost">The mirror of <c>--download-host</c>; null when the command line gave none.</param>
    /// <param name="driver">The driver: it takes the arguments and returns its exit code.</param>
    /// <returns>The answer of the install.</returns>
    public static Answer RunInEnvironment(IEnumerable<string> variableNames, string? downloadHost, Func<string[], int> driver) =>
        RunInEnvironment(variableNames, browsersPath: null, downloadHost, driver);

    /// <summary>
    /// Installs Chromium through the given driver, after the check of every name of the
    /// environment (<see cref="IsRefusedVariable"/>, whatever the value, an empty one too), of
    /// the folder of the browsers (<see cref="IsFullBrowsersPath"/>) and of the mirror.
    /// </summary>
    /// <param name="variableNames">The names of the variables of the environment.</param>
    /// <param name="browsersPath">The value of <see cref="BrowsersPathVariable"/>; null when it is unset.</param>
    /// <param name="downloadHost">The mirror of <c>--download-host</c>; null when the command line gave none.</param>
    /// <param name="driver">The driver: it takes the arguments and returns its exit code.</param>
    /// <returns>The answer of the install.</returns>
    public static Answer RunInEnvironment(
        IEnumerable<string> variableNames, string? browsersPath, string? downloadHost, Func<string[], int> driver)
    {
        ArgumentNullException.ThrowIfNull(variableNames);
        ArgumentNullException.ThrowIfNull(driver);

        if (variableNames.Any(name => IsRefusedVariable(name)))
        {
            return new Answer(Refused, ExitCode.Usage);
        }

        if (browsersPath is not null && !IsFullBrowsersPath(browsersPath))
        {
            return new Answer(BadBrowsersPath, ExitCode.Usage);
        }

        if (downloadHost is not null && !IsHttpsAddress(downloadHost))
        {
            return new Answer(BadDownloadHost, ExitCode.Usage);
        }

        return Run(driver);
    }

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
        catch (Exception exception) when (
            exception is Win32Exception or InvalidOperationException or IOException or
            UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // The driver did not start or broke off (the start of its process, a missing
            // folder or file, a platform it does not run on): one answer, and the reason never
            // reaches the console.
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

    // The name without an npm prefix (in any case), or the name itself.
    private static string WithoutNpmPrefix(string name)
    {
        foreach (string prefix in (string[])[NpmPackageConfigPrefix, NpmConfigPrefix])
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return name[prefix.Length..];
            }
        }

        return name;
    }

    // The name in lower case, as getFromENV builds the npm forms (names of ASCII letters and
    // underscores only).
    private static string LowerCase(string name)
    {
        return string.Create(name.Length, name, static (span, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                span[i] = char.ToLowerInvariant(source[i]);
            }
        });
    }

    // Tells whether the name is of the form PLAYWRIGHT_*DOWNLOAD_HOST, in any case.
    private static bool IsDownloadHost(string name)
    {
        return name.Length >= PlaywrightPrefix.Length + DownloadHostSuffix.Length &&
            name.StartsWith(PlaywrightPrefix, StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(DownloadHostSuffix, StringComparison.OrdinalIgnoreCase);
    }

    // Tells whether the mirror is an absolute https address with a host, no user part and
    // no control character or space.
    private static bool IsHttpsAddress(string value)
    {
        return !value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) &&
            Uri.TryCreate(value, UriKind.Absolute, out Uri? address) &&
            string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) &&
            address.Host.Length > 0 &&
            address.UserInfo.Length is 0;
    }
}
