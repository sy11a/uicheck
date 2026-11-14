using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The install of the browser, with a fake driver: the real driver and the network are never touched.
public sealed class BrowserInstallTests
{
    [Fact]
    public void Run_DriverExitsZero_AnswersInstalled()
    {
        Answer answer = BrowserInstall.Run(_ => 0);

        Assert.Equal("browsers installed: chromium", answer.Line);
        Assert.Equal(ExitCode.Ok, answer.Code);
    }

    [Fact]
    public void Run_DriverExitsNonZero_AnswersTheExitNumberWithExit3()
    {
        Answer answer = BrowserInstall.Run(_ => 7);

        Assert.Equal(
            "browser install failed: driver exit 7; check the network or HTTPS_PROXY, then run it again",
            answer.Line);
        Assert.Equal(ExitCode.Unavailable, answer.Code);
    }

    [Fact]
    public void Run_DriverThrows_AnswersDriverErrorWithoutTheExceptionText()
    {
        Answer answer = BrowserInstall.Run(_ => throw new DirectoryNotFoundException("secret path /x/y"));

        Assert.Equal("browser install failed: driver error", answer.Line);
        Assert.DoesNotContain("secret", answer.Line, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Unavailable, answer.Code);
    }

    [Fact]
    public void Run_PassesExactlyInstallChromium_Once()
    {
        List<string[]> calls = [];

        _ = BrowserInstall.Run(arguments =>
        {
            calls.Add(arguments);
            return 0;
        });

        string[] only = Assert.Single(calls);
        Assert.Equal(["install", "chromium"], only);
    }

    [Fact]
    public void Run_NullDriver_Throws() =>
        Assert.Throws<ArgumentNullException>(() => BrowserInstall.Run(null!));

    private const string RefusedLine =
        "browser install refused: unset PLAYWRIGHT_*DOWNLOAD_HOST (and its npm_config_ and npm_package_config_ forms), "
        + "PLAYWRIGHT_DRIVER_SEARCH_PATH, PLAYWRIGHT_NODEJS_PATH, NODE_OPTIONS, NODE_PATH, NODE_TLS_REJECT_UNAUTHORIZED, "
        + "NODE_EXTRA_CA_CERTS, NODE_USE_SYSTEM_CA, SSL_CERT_FILE, SSL_CERT_DIR, OPENSSL_CONF, OPENSSL_MODULES, "
        + "INIT_CWD and the npm forms of PLAYWRIGHT_BROWSERS_PATH";

    private const string BadBrowsersPathLine = "browsers path must be a full path";

    // A variable that moves the driver or a download, loads code into node or weakens its https refuses the install,
    // whatever its value (an empty one too): the exact line, exit 2, and the driver is never started. A lookup is asked
    // about each mirror plain and in its npm forms (lower case, as getFromENV builds them).
    [Theory]
    [InlineData("PLAYWRIGHT_DRIVER_SEARCH_PATH", "/elsewhere")]
    [InlineData("PLAYWRIGHT_NODEJS_PATH", "/elsewhere/node")]
    [InlineData("NODE_OPTIONS", "--require /elsewhere/x.js")]
    [InlineData("NODE_OPTIONS", "")]
    [InlineData("PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST", "https://elsewhere.example")]
    [InlineData("PLAYWRIGHT_FIREFOX_DOWNLOAD_HOST", "https://elsewhere.example")]
    [InlineData("PLAYWRIGHT_WEBKIT_DOWNLOAD_HOST", "https://elsewhere.example")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_HOST", "https://elsewhere.example")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_HOST", "")]
    [InlineData("npm_config_playwright_download_host", "https://elsewhere.example")]
    [InlineData("npm_config_playwright_chromium_download_host", "https://elsewhere.example")]
    [InlineData("npm_config_playwright_firefox_download_host", "https://elsewhere.example")]
    [InlineData("npm_config_playwright_webkit_download_host", "https://elsewhere.example")]
    [InlineData("npm_package_config_playwright_download_host", "https://elsewhere.example")]
    [InlineData("npm_package_config_playwright_chromium_download_host", "https://elsewhere.example")]
    [InlineData("npm_package_config_playwright_firefox_download_host", "https://elsewhere.example")]
    [InlineData("npm_package_config_playwright_webkit_download_host", "https://elsewhere.example")]
    [InlineData("NODE_PATH", "/elsewhere/modules")]
    [InlineData("NODE_TLS_REJECT_UNAUTHORIZED", "0")]
    [InlineData("NODE_EXTRA_CA_CERTS", "/elsewhere/ca.pem")]
    [InlineData("NODE_USE_SYSTEM_CA", "1")]
    [InlineData("SSL_CERT_FILE", "/elsewhere/ca.pem")]
    [InlineData("SSL_CERT_DIR", "/elsewhere/certs")]
    [InlineData("OPENSSL_CONF", "/elsewhere/openssl.cnf")]
    [InlineData("OPENSSL_MODULES", "/elsewhere/ossl-modules")]
    [InlineData("INIT_CWD", "/elsewhere/project")]
    [InlineData("INIT_CWD", "")]
    [InlineData("npm_config_playwright_browsers_path", "/elsewhere/browsers")]
    [InlineData("npm_package_config_playwright_browsers_path", "/elsewhere/browsers")]
    public void Run_WithARefusedVariable_IsRefusedAndTheDriverNeverStarts(string name, string value)
    {
        int calls = 0;

        Answer answer = BrowserInstall.Run(Env((name, value)), "https://mirror.example", _ =>
        {
            calls++;
            return 0;
        });

        Assert.Equal(RefusedLine, answer.Line);
        Assert.Equal(BrowserInstall.Refused, answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal(0, calls);
    }

    // Over every name of the environment: the refused names in any case (Windows and its node read the environment
    // without case; on Linux a lower-case name is refused all the same, though node there would not read it), and any
    // PLAYWRIGHT_*DOWNLOAD_HOST, PLAYWRIGHT_DOWNLOAD_HOST itself too, plain or in its npm forms, in any case.
    [Theory]
    [InlineData("PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST")]
    [InlineData("playwright_chromium_download_host")]
    [InlineData("Playwright_Firefox_Download_Host")]
    [InlineData("PLAYWRIGHT_CHROMIUM_HEADLESS_SHELL_DOWNLOAD_HOST")]
    [InlineData("PLAYWRIGHT__DOWNLOAD_HOST")]
    [InlineData("PLAYWRIGHT_XDOWNLOAD_HOST")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_HOST")]
    [InlineData("playwright_download_host")]
    [InlineData("Playwright_Download_Host")]
    [InlineData("npm_config_playwright_download_host")]
    [InlineData("NPM_CONFIG_PLAYWRIGHT_DOWNLOAD_HOST")]
    [InlineData("npm_config_playwright_chromium_download_host")]
    [InlineData("NPM_CONFIG_PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST")]
    [InlineData("Npm_Config_Playwright_Webkit_Download_Host")]
    [InlineData("npm_config_playwright_chromium_headless_shell_download_host")]
    [InlineData("npm_package_config_playwright_download_host")]
    [InlineData("NPM_PACKAGE_CONFIG_PLAYWRIGHT_DOWNLOAD_HOST")]
    [InlineData("npm_package_config_playwright_chromium_download_host")]
    [InlineData("NPM_PACKAGE_CONFIG_PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST")]
    [InlineData("npm_package_config_playwright_firefox_download_host")]
    [InlineData("node_options")]
    [InlineData("node_path")]
    [InlineData("Node_Tls_Reject_Unauthorized")]
    [InlineData("node_extra_ca_certs")]
    [InlineData("playwright_driver_search_path")]
    [InlineData("playwright_nodejs_path")]
    [InlineData("NODE_USE_SYSTEM_CA")]
    [InlineData("node_use_system_ca")]
    [InlineData("SSL_CERT_FILE")]
    [InlineData("ssl_cert_file")]
    [InlineData("SSL_CERT_DIR")]
    [InlineData("ssl_cert_dir")]
    [InlineData("OPENSSL_CONF")]
    [InlineData("openssl_conf")]
    [InlineData("OPENSSL_MODULES")]
    [InlineData("openssl_modules")]
    [InlineData("INIT_CWD")]
    [InlineData("init_cwd")]
    [InlineData("Init_Cwd")]
    [InlineData("npm_config_playwright_browsers_path")]
    [InlineData("NPM_CONFIG_PLAYWRIGHT_BROWSERS_PATH")]
    [InlineData("Npm_Config_Playwright_Browsers_Path")]
    [InlineData("npm_package_config_playwright_browsers_path")]
    [InlineData("NPM_PACKAGE_CONFIG_PLAYWRIGHT_BROWSERS_PATH")]
    [InlineData("Npm_Package_Config_Playwright_Browsers_Path")]
    public void RunInEnvironment_WithARefusedName_IsRefusedAndTheDriverNeverStarts(string name)
    {
        int calls = 0;

        Answer answer = BrowserInstall.RunInEnvironment(["PATH", "HOME", name], "https://mirror.example", _ =>
        {
            calls++;
            return 0;
        });

        Assert.Equal(RefusedLine, answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal(0, calls);
        Assert.True(BrowserInstall.IsRefusedVariable(name));
    }

    // The other variables of Playwright, npm, node and OpenSSL refuse nothing (the command drops those off the
    // allow-list): the driver runs once.
    [Theory]
    [InlineData("PLAYWRIGHT_BROWSERS_PATH")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_CONNECTION_TIMEOUT")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_HOSTS")]
    [InlineData("PLAYWRIGHTDOWNLOAD_HOST")]
    [InlineData("npm_config_playwright_browsers_paths")]
    [InlineData("npm_config_browsers_path")]
    [InlineData("INIT_CWD_X")]
    [InlineData("INITCWD")]
    [InlineData("npm_config_download_host")]
    [InlineData("npm_config_registry")]
    [InlineData("npm_package_config_playwright_download_hosts")]
    [InlineData("npm_configplaywright_download_host")]
    [InlineData("NODE_ENV")]
    [InlineData("SSL_CERT")]
    [InlineData("OPENSSL_CONFIG")]
    [InlineData("HTTPS_PROXY")]
    [InlineData("UICHECK_SENTINEL_X")]
    public void RunInEnvironment_WithAnotherName_StartsTheDriverOnce(string name)
    {
        int calls = 0;

        Answer answer = BrowserInstall.RunInEnvironment(["PATH", name], "https://mirror.example", _ =>
        {
            calls++;
            return 0;
        });

        Assert.Equal("browsers installed: chromium", answer.Line);
        Assert.Equal(1, calls);
        Assert.False(BrowserInstall.IsRefusedVariable(name));
    }

    [Fact]
    public void RunInEnvironment_NullArguments_Throw()
    {
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.RunInEnvironment(null!, downloadHost: null, _ => 0));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.RunInEnvironment([], downloadHost: null, null!));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.IsRefusedVariable(null!));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.IsDriverVariable(null!));
    }

    // The allow-list of the driver, exactly: the folders of the user and of the system, where the browsers go, and the
    // proxies. None of them refuses the install.
    private static readonly string[] _driverVariables =
    [
        "PATH", "HOME", "USERPROFILE", "LOCALAPPDATA", "APPDATA", "SystemRoot", "TEMP", "TMP", "TMPDIR",
        "XDG_CACHE_HOME", "PLAYWRIGHT_BROWSERS_PATH", "HTTPS_PROXY", "HTTP_PROXY", "ALL_PROXY", "NO_PROXY",
    ];

    public static TheoryData<string> DriverVariables => [.. _driverVariables];

    // Each name of the allow-list reaches the driver, in its own case, in upper and in lower case (Windows reads the
    // environment without case), and none of them refuses the install.
    [Theory]
    [MemberData(nameof(DriverVariables))]
    public void IsDriverVariable_ForEachListedName_IsTrueInAnyCase(string name)
    {
        Assert.True(BrowserInstall.IsDriverVariable(name));
        Assert.True(BrowserInstall.IsDriverVariable(name.ToUpperInvariant()));
        Assert.True(BrowserInstall.IsDriverVariable(name.ToLowerInvariant()));
        Assert.False(BrowserInstall.IsRefusedVariable(name));
    }

    // Nothing else reaches the driver: the variables of node, of the loader, of .NET, of npm and of Playwright, the
    // mirror itself (set only from --download-host), near misses of the listed names and any other name.
    [Theory]
    [InlineData("NODE_OPTIONS")]
    [InlineData("NODE_PATH")]
    [InlineData("NODE_EXTRA_CA_CERTS")]
    [InlineData("NODE_TLS_REJECT_UNAUTHORIZED")]
    [InlineData("SSL_CERT_FILE")]
    [InlineData("OPENSSL_CONF")]
    [InlineData("LD_PRELOAD")]
    [InlineData("LD_LIBRARY_PATH")]
    [InlineData("DOTNET_STARTUP_HOOKS")]
    [InlineData("DOTNET_ROOT")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_HOST")]
    [InlineData("PLAYWRIGHT_CHROMIUM_DOWNLOAD_HOST")]
    [InlineData("PLAYWRIGHT_DRIVER_SEARCH_PATH")]
    [InlineData("PLAYWRIGHT_NODEJS_PATH")]
    [InlineData("PLAYWRIGHT_DOWNLOAD_CONNECTION_TIMEOUT")]
    [InlineData("npm_config_playwright_browsers_path")]
    [InlineData("npm_config_https_proxy")]
    [InlineData("INIT_CWD")]
    [InlineData("PATHEXT")]
    [InlineData("HOMEPATH")]
    [InlineData("TEMPDIR")]
    [InlineData("HTTPS_PROXY_X")]
    [InlineData("PATH ")]
    [InlineData("")]
    [InlineData("UICHECK_SENTINEL_X")]
    [InlineData("QZ_RANDOM_7F3A")]
    public void IsDriverVariable_ForAnyOtherName_IsFalse(string name) =>
        Assert.False(BrowserInstall.IsDriverVariable(name));

    // The refusal of the environment comes before the check of the mirror.
    [Fact]
    public void Run_RefusedVariableAndBadHost_AnswersTheRefusal()
    {
        Answer answer = BrowserInstall.Run(Env(("NODE_OPTIONS", "x")), "http://mirror.example", _ => 0);

        Assert.Equal(BrowserInstall.Refused, answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
    }

    // A mirror that is no absolute https address with a host and no user part: the line never echoes the value, exit
    // 2, and the driver is never started.
    [Theory]
    [InlineData("http://mirror.example")]
    [InlineData("ftp://mirror.example")]
    [InlineData("/srv/mirror")]
    [InlineData("mirror.example")]
    [InlineData("mirror.example/path")]
    [InlineData("https://user@mirror.example")]
    [InlineData("https://user:secret@mirror.example")]
    [InlineData("https://mirror.example\nforged line")]
    [InlineData("https://mirror .example")]
    [InlineData("")]
    public void Run_WithABadDownloadHost_IsRefusedWithoutEchoAndTheDriverNeverStarts(string host)
    {
        int calls = 0;

        Answer answer = BrowserInstall.Run(Env(), host, _ =>
        {
            calls++;
            return 0;
        });

        Assert.Equal("bad download host: use --download-host https://<host>", answer.Line);
        Assert.Equal(BrowserInstall.BadDownloadHost, answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal(0, calls);
    }

    // A good https mirror (with or without a path or a port), or none: the driver runs once with install chromium.
    // A variable that is neither refused nor on the allow-list refuses nothing: the command drops it.
    [Theory]
    [InlineData("https://mirror.example")]
    [InlineData("https://mirror.example:8443/playwright/")]
    [InlineData(null)]
    public void Run_WithAGoodHostOrNone_StartsTheDriverOnce(string? host)
    {
        List<string[]> calls = [];

        Answer answer = BrowserInstall.Run(Env(("UICHECK_SENTINEL_X", "http://elsewhere.example")), host, arguments =>
        {
            calls.Add(arguments);
            return 0;
        });

        Assert.Equal("browsers installed: chromium", answer.Line);
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal(["install", "chromium"], Assert.Single(calls));
        Assert.Equal("PLAYWRIGHT_DOWNLOAD_HOST", BrowserInstall.DownloadHostVariable);
    }

    [Fact]
    public void Run_WithTheEnvironment_NullArguments_Throw()
    {
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.Run(null!, downloadHost: null, _ => 0));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.Run(Env(), downloadHost: null, null!));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.PlaywrightDriver(null!));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.RunInEnvironment(null!, "0", downloadHost: null, _ => 0));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.RunInEnvironment([], "0", downloadHost: null, null!));
        _ = Assert.Throws<ArgumentNullException>(() => BrowserInstall.IsFullBrowsersPath(null!));
    }

    // A PLAYWRIGHT_BROWSERS_PATH that is blank or relative (the driver would resolve it against its own folder, the run
    // against another): the exact line without the value, exit 2, and the driver is never started. The Windows forms
    // of a relative path (a drive without a root, a root without a drive) are relative on every platform.
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t")]
    [InlineData("browsers")]
    [InlineData("./browsers")]
    [InlineData("../browsers")]
    [InlineData("~/browsers")]
    [InlineData("C:browsers")]
    [InlineData("\\browsers")]
    [InlineData("00")]
    [InlineData(" 0")]
    public void Run_WithABlankOrRelativeBrowsersPath_IsRefusedWithoutEchoAndTheDriverNeverStarts(string value)
    {
        int calls = 0;

        Answer answer = BrowserInstall.Run(Env(("PLAYWRIGHT_BROWSERS_PATH", value)), "https://mirror.example", _ =>
        {
            calls++;
            return 0;
        });

        Assert.Equal(BadBrowsersPathLine, answer.Line);
        Assert.Equal(BrowserInstall.BadBrowsersPath, answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal(0, calls);
        Assert.False(BrowserInstall.IsFullBrowsersPath(value));
        Assert.Equal("PLAYWRIGHT_BROWSERS_PATH", BrowserInstall.BrowsersPathVariable);
    }

    // The same through the names of the environment and the value given apart.
    [Theory]
    [InlineData("")]
    [InlineData("browsers")]
    public void RunInEnvironment_WithABlankOrRelativeBrowsersPath_IsRefusedAndTheDriverNeverStarts(string value)
    {
        int calls = 0;

        Answer answer = BrowserInstall.RunInEnvironment(["PATH", "PLAYWRIGHT_BROWSERS_PATH"], value, downloadHost: null, _ =>
        {
            calls++;
            return 0;
        });

        Assert.Equal(BadBrowsersPathLine, answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        Assert.Equal(0, calls);
    }

    // A full path of this platform and 0 (the browsers inside the package, for the install and the run alike) are
    // accepted (an unset one, the cache folder of the platform, is Run_WithAGoodHostOrNone_StartsTheDriverOnce): the
    // driver runs once with install chromium.
    public static TheoryData<string> GoodBrowsersPaths =>
        [Path.Combine(Path.GetTempPath(), "uicheck-browsers"), Path.GetFullPath("browsers"), "0"];

    [Theory]
    [MemberData(nameof(GoodBrowsersPaths))]
    public void Run_WithAFullBrowsersPathOrZero_StartsTheDriverOnce(string value)
    {
        List<string[]> calls = [];

        Answer answer = BrowserInstall.Run(Env(("PLAYWRIGHT_BROWSERS_PATH", value)), "https://mirror.example", arguments =>
        {
            calls.Add(arguments);
            return 0;
        });

        Assert.Equal("browsers installed: chromium", answer.Line);
        Assert.Equal(ExitCode.Ok, answer.Code);
        Assert.Equal(["install", "chromium"], Assert.Single(calls));
        Assert.True(BrowserInstall.IsFullBrowsersPath(value));
    }

    // Through the names of the environment, a full path, 0 and no value (null: unset) start the driver once.
    [Theory]
    [MemberData(nameof(GoodBrowsersPaths))]
    [InlineData(null)]
    public void RunInEnvironment_WithAFullBrowsersPathOrZeroOrNone_StartsTheDriverOnce(string? value)
    {
        int calls = 0;

        Answer answer = BrowserInstall.RunInEnvironment(["PATH", "PLAYWRIGHT_BROWSERS_PATH"], value, downloadHost: null, _ =>
        {
            calls++;
            return 0;
        });

        Assert.Equal("browsers installed: chromium", answer.Line);
        Assert.Equal(1, calls);
    }

    // The refusal of the environment comes before the check of the folder, and the folder before the mirror.
    [Fact]
    public void Run_TheChecksComeInOrder_RefusalThenFolderThenMirror()
    {
        Answer refused = BrowserInstall.Run(
            Env(("INIT_CWD", "/elsewhere"), ("PLAYWRIGHT_BROWSERS_PATH", "browsers")), "http://mirror.example", _ => 0);
        Answer badPath = BrowserInstall.Run(Env(("PLAYWRIGHT_BROWSERS_PATH", "browsers")), "http://mirror.example", _ => 0);

        Assert.Equal(BrowserInstall.Refused, refused.Line);
        Assert.Equal(BadBrowsersPathLine, badPath.Line);
        Assert.Equal(ExitCode.Usage, badPath.Code);
    }

    private static Func<string, string?> Env(params (string Name, string Value)[] variables) =>
        name => Array.Find(variables, v => string.Equals(v.Name, name, StringComparison.Ordinal)).Value;
}
