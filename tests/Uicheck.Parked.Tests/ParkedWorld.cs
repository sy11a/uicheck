using Uicheck.Browser.Tests;
using Uicheck.Testing;
using Xunit;

namespace Uicheck.Parked.Tests;

// A lab (fixture site, state directory with the login, host) with a sites.json that names it, and the
// variables of the process that point the helpers at both.
internal sealed class ParkedWorld : IAsyncDisposable
{
    public LabHost Lab { get; private set; } = null!;

    public string ConfigDirectory { get; private set; } = string.Empty;

    public static async Task<ParkedWorld> StartAsync(bool acuui)
    {
        LabHost lab = await LabHost.StartAsync(login: true, acuui: acuui);
        string config = Directory.CreateTempSubdirectory("uct-cfg-").FullName;
        await File.WriteAllTextAsync(
            Path.Combine(config, "sites.json"),
            SitesJson(lab.Fixture.BaseAddress, acuui ? "acuui" : null),
            TestContext.Current.CancellationToken);
        return new ParkedWorld
        {
            Lab = lab,
            ConfigDirectory = config,
        };
    }

    // Points the variables of the process at this lab until the scope is disposed: the classes of tests
    // share the process, and the lab of another class may be alive at the same time.
    public ParkedEnv Use()
    {
        return new ParkedEnv()
            .Set("UICHECK_CONFIG_DIR", ConfigDirectory)
            .Set("UICHECK_STATE_DIR", Lab.StateRoot)
            .Set("UICHECK_SITE", value: null)
            .Set("UICHECK_TRACE_DIR", value: null);
    }

    // The file of the sites of the lab: the same profile the host of the lab has.
    public static string SitesJson(Uri baseAddress, string? layer)
    {
        string origin = baseAddress.GetLeftPart(UriPartial.Authority);
        string layerPart = layer is null ? string.Empty : "\"layer\": \"" + layer + "\",";
        return "{ \"sites\": { \"lab\": { \"baseUrl\": \"" + origin + "\"" + BundledBrowser.ChannelJson() + "," + layerPart
            + " \"loginUrl\": \"/__login/auto\","
            + " \"loginProbe\": { \"url\": \"/__login/home\", \"selector\": \"#signed-in\" },"
            + " \"build\": { \"page\": \"js:window.__BUILD__\", \"server\": \"/__build\", \"serverJson\": \"build\","
            + " \"bundle\": \"/static/app.*.js\" } } } }";
    }

    public async ValueTask DisposeAsync()
    {
        await Lab.DisposeAsync();
        if (Directory.Exists(ConfigDirectory))
        {
            Directory.Delete(ConfigDirectory, recursive: true);
        }
    }
}
