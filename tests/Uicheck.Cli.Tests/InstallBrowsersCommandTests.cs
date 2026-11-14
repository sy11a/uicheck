using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Cli.Tests;

// install-browsers through the entry point, on the refusals only: the driver is never started, so no download is
// ever made. That the driver did not start shows three ways: the answer is the one line on stdout with nothing on
// stderr (the driver prints its progress there), PLAYWRIGHT_BROWSERS_PATH (a fresh folder name) is never created,
// and the sentinel variable this test sets is still there (it is off the allow-list of the driver, so the command
// removes it from the environment when it starts the driver). The environment is process-wide, so these tests run
// one at a time.
[Collection("console")]
public sealed class InstallBrowsersCommandTests
{
    private const string RefusedLine =
        "browser install refused: unset PLAYWRIGHT_*DOWNLOAD_HOST (and its npm_config_ and npm_package_config_ forms), "
        + "PLAYWRIGHT_DRIVER_SEARCH_PATH, PLAYWRIGHT_NODEJS_PATH, NODE_OPTIONS, NODE_PATH, NODE_TLS_REJECT_UNAUTHORIZED, "
        + "NODE_EXTRA_CA_CERTS, NODE_USE_SYSTEM_CA, SSL_CERT_FILE, SSL_CERT_DIR, OPENSSL_CONF, OPENSSL_MODULES, "
        + "INIT_CWD and the npm forms of PLAYWRIGHT_BROWSERS_PATH\n";

    private const string BadBrowsersPathLine = "browsers path must be a full path\n";

    private const string BadHostLine = "bad download host: use --download-host https://<host>\n";

    // A variable off the allow-list of the driver: the command removes it when it starts the driver.
    private const string SentinelName = "UICHECK_SENTINEL_X";

    private const string Sentinel = "https://sentinel.invalid";

    // Each refused variable, and on Linux (where the environment has case) a lower-case name too: the command checks
    // every name of the environment without case, so a lower-case one is refused all the same. The variables of
    // OpenSSL are set in lower case only: on Linux OpenSSL, which this process uses too, never reads those.
    [Theory]
    [InlineData("PLAYWRIGHT_DRIVER_SEARCH_PATH", "/nonexistent-driver")]
    [InlineData("PLAYWRIGHT_NODEJS_PATH", "/nonexistent-node")]
    [InlineData("NODE_OPTIONS", "--require /nonexistent.js")]
    [InlineData("PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("PLAYWRIGHT_FIREFOX_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("playwright_chromium_download_host", "https://elsewhere.invalid")]
    [InlineData("PLAYWRIGHT_OTHER_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("playwright_download_host", "https://elsewhere.invalid")]
    [InlineData("npm_config_playwright_download_host", "https://elsewhere.invalid")]
    [InlineData("NPM_CONFIG_PLAYWRIGHT_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("npm_config_playwright_chromium_download_host", "https://elsewhere.invalid")]
    [InlineData("NPM_CONFIG_PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("npm_package_config_playwright_download_host", "https://elsewhere.invalid")]
    [InlineData("NPM_PACKAGE_CONFIG_PLAYWRIGHT_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("npm_package_config_playwright_chromium_download_host", "https://elsewhere.invalid")]
    [InlineData("NPM_PACKAGE_CONFIG_PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST", "https://elsewhere.invalid")]
    [InlineData("node_options", "--require /nonexistent.js")]
    [InlineData("NODE_PATH", "/nonexistent-modules")]
    [InlineData("NODE_TLS_REJECT_UNAUTHORIZED", "0")]
    [InlineData("NODE_EXTRA_CA_CERTS", "/nonexistent-ca.pem")]
    [InlineData("NODE_USE_SYSTEM_CA", "1")]
    [InlineData("ssl_cert_file", "/nonexistent-ca.pem")]
    [InlineData("ssl_cert_dir", "/nonexistent-certs")]
    [InlineData("openssl_conf", "/nonexistent-openssl.cnf")]
    [InlineData("openssl_modules", "/nonexistent-ossl-modules")]
    [InlineData("INIT_CWD", "/nonexistent-project")]
    [InlineData("init_cwd", "/nonexistent-project")]
    [InlineData("npm_config_playwright_browsers_path", "/nonexistent-browsers")]
    [InlineData("NPM_CONFIG_PLAYWRIGHT_BROWSERS_PATH", "/nonexistent-browsers")]
    [InlineData("npm_package_config_playwright_browsers_path", "/nonexistent-browsers")]
    [InlineData("NPM_PACKAGE_CONFIG_PLAYWRIGHT_BROWSERS_PATH", "/nonexistent-browsers")]
    public void InstallBrowsers_WithARefusedVariable_IsExit2WithTheLineAndNoDriver(string name, string value)
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error, bool browsersMade, string? sentinel) =
            Run(sandbox, (name, value), "install-browsers", "--download-host", "https://mirror.example");

        Assert.Equal(2, exitCode);
        Assert.Equal(RefusedLine, output);
        Assert.Empty(error);
        Assert.False(browsersMade);
        Assert.Equal(Sentinel, sentinel);
    }

    // http, a path, a bare host and a user part are no https address: the line never echoes the value.
    [Theory]
    [InlineData("http://mirror.example")]
    [InlineData("/srv/mirror")]
    [InlineData("mirror.example")]
    [InlineData("https://user:SECRETWORD@mirror.example")]
    public void InstallBrowsers_WithABadDownloadHost_IsExit2WithTheLineAndNoDriver(string host)
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error, bool browsersMade, string? sentinel) =
            Run(sandbox, variable: null, "install-browsers", "--download-host", host);

        Assert.Equal(2, exitCode);
        Assert.Equal(BadHostLine, output);
        Assert.Empty(error);
        Assert.DoesNotContain("SECRETWORD", output, StringComparison.Ordinal);
        Assert.False(browsersMade);
        Assert.Equal(Sentinel, sentinel);
    }

    // PLAYWRIGHT_DOWNLOAD_HOST in the environment (in any case) refuses the install, and the refusal comes before the
    // check of the mirror: with a bad --download-host the answer is the refusal.
    [Theory]
    [InlineData("PLAYWRIGHT_DOWNLOAD_HOST")]
    [InlineData("playwright_download_host")]
    public void InstallBrowsers_WithPlaywrightDownloadHostAndABadMirror_IsTheRefusal(string name)
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error, bool browsersMade, string? sentinel) =
            Run(sandbox, (name, "https://elsewhere.invalid"), "install-browsers", "--download-host", "http://mirror.example");

        Assert.Equal(2, exitCode);
        Assert.Equal(RefusedLine, output);
        Assert.Empty(error);
        Assert.False(browsersMade);
        Assert.Equal(Sentinel, sentinel);
    }

    // A PLAYWRIGHT_BROWSERS_PATH that is blank or relative: exit 2 with the line, the value never echoed, and the
    // driver never started. (An empty value cannot be set from .NET, which removes the variable instead.)
    [Theory]
    [InlineData(" ")]
    [InlineData("nonexistent-browsers-QZ7")]
    [InlineData("./nonexistent-browsers-QZ7")]
    public void InstallBrowsers_WithABlankOrRelativeBrowsersPath_IsExit2WithTheLineAndNoDriver(string value)
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error, _, string? sentinel) =
            RunWithBrowsersPath(sandbox, variable: null, value, "install-browsers", "--download-host", "https://mirror.example");

        Assert.Equal(2, exitCode);
        Assert.Equal(BadBrowsersPathLine, output);
        Assert.Empty(error);
        Assert.DoesNotContain("QZ7", output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(value.Trim()));
        Assert.Equal(Sentinel, sentinel);
    }

    // A refused variable comes before the check of the folder: with a relative folder the answer is the refusal.
    [Fact]
    public void InstallBrowsers_WithInitCwdAndARelativeBrowsersPath_IsTheRefusal()
    {
        using CliSandbox sandbox = new();

        (int exitCode, string output, string error, _, string? sentinel) =
            RunWithBrowsersPath(sandbox, ("INIT_CWD", "/nonexistent-project"), "nonexistent-browsers-QZ7", "install-browsers");

        Assert.Equal(2, exitCode);
        Assert.Equal(RefusedLine, output);
        Assert.Empty(error);
        Assert.Equal(Sentinel, sentinel);
    }

    // Runs the entry point with every refused variable of this machine unset (one variable set when given),
    // PLAYWRIGHT_BROWSERS_PATH at a folder that does not exist yet and the sentinel set; all are put back afterwards.
    // The sentinel is off the allow-list of the driver, so it is still there only when the driver never started.
    private static (int ExitCode, string Out, string Error, bool BrowsersMade, string? Sentinel) Run(
        CliSandbox sandbox, (string Name, string Value)? variable, params string[] arguments) =>
        RunWithBrowsersPath(sandbox, variable, browsersPath: null, arguments);

    // The same, with PLAYWRIGHT_BROWSERS_PATH at the given value instead (the folder of the sandbox when null).
    private static (int ExitCode, string Out, string Error, bool BrowsersMade, string? Sentinel) RunWithBrowsersPath(
        CliSandbox sandbox, (string Name, string Value)? variable, string? browsersPath, params string[] arguments)
    {
        Assert.False(BrowserInstall.IsDriverVariable(SentinelName));
        Assert.False(BrowserInstall.IsRefusedVariable(SentinelName));

        string browsers = Path.Combine(sandbox.Root, "browsers");
        string[] refused =
            [.. Environment.GetEnvironmentVariables().Keys.OfType<string>().Where(name => BrowserInstall.IsRefusedVariable(name))];
        List<string> names = [.. refused, "PLAYWRIGHT_BROWSERS_PATH", SentinelName];
        if (variable is { } given)
        {
            names.Add(given.Name);
        }

        string?[] original = [.. names.Select(name => Environment.GetEnvironmentVariable(name))];
        try
        {
            foreach (string name in refused)
            {
                Environment.SetEnvironmentVariable(name, value: null);
            }

            if (variable is { } set)
            {
                Environment.SetEnvironmentVariable(set.Name, set.Value);
            }

            Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH", browsersPath ?? browsers);
            Environment.SetEnvironmentVariable(SentinelName, Sentinel);
            (int exitCode, string output, string error) = sandbox.Run(arguments);
            return (exitCode, output, error, Directory.Exists(browsers), Environment.GetEnvironmentVariable(SentinelName));
        }
        finally
        {
            for (int i = 0; i < names.Count; i++)
            {
                Environment.SetEnvironmentVariable(names[i], original[i]);
            }
        }
    }
}
