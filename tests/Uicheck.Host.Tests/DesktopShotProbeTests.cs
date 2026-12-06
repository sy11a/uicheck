using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Uicheck.Browser.Tests;
using Uicheck.Core.Host;
using Uicheck.Core.Shots;
using Xunit;

namespace Uicheck.Host.Tests;

// The probe of the desktop fix: the same element of the lab (Order.OrderNbr on SO301000) shot through the host (an
// in-process host whose browser is launched with the environment given, as the host of the executable launches it) and
// through a parked test (a child `dotnet test` of the shipped template with the packed Uicheck.Testing), each once with
// XDG_CURRENT_DESKTOP=KDE in the environment and once without. ShotDiff with no tolerance finds no difference in any of
// the four pairs. No control with the environment as it is: the core has no such launch any more. The variable is set in this process for the start of each host only. It starts processes, so it is large (R-025).
[Collection(ParkedPackage.Collection)]
public sealed partial class DesktopShotProbeTests(LoggedInAcuuiLab fixture, ITestOutputHelper output) : IClassFixture<LoggedInAcuuiLab>
{
    private const string Desktop = "XDG_CURRENT_DESKTOP";

    private const string Screen = "SO301000";

    private const string Element = "Order.OrderNbr";

    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly LabHost _lab = fixture.Lab;

    [GeneratedRegex(@"^(?<path>\S+) \d+x\d+ tokens=\d+$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 10000)]
    private static partial Regex ShotLine { get; }

    [Fact]
    public async Task Shot_ThroughTheHostAndThroughAParkedTest_WithAndWithoutTheDesktop_AreTheSameAsync()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("the probe runs its children on Linux");
            return;
        }

        output.WriteLine("XDG_CURRENT_DESKTOP of this process: " + (Environment.GetEnvironmentVariable(Desktop) ?? "(none)"));
        string scratch = Directory.CreateTempSubdirectory("uct-desk-").FullName;
        try
        {
            Dictionary<string, string> host = new(StringComparer.Ordinal)
            {
                ["host"] = await HostShotAsync(scratch, "host", desktop: null),
                ["host+KDE"] = await HostShotAsync(scratch, "host-kde", desktop: "KDE"),
            };

            (string parkDir, Dictionary<string, string?> environment) = await PrepareAsync(scratch);
            Dictionary<string, string> parked = new(StringComparer.Ordinal)
            {
                ["parked"] = await ParkedShotAsync(scratch, parkDir, environment, "parked", desktop: null),
                ["parked+KDE"] = await ParkedShotAsync(scratch, parkDir, environment, "parked-kde", desktop: "KDE"),
            };

            List<string> different = [];
            foreach ((string hostName, string hostShot) in host)
            {
                foreach ((string parkedName, string parkedShot) in parked)
                {
                    ShotDiffResult result = ShotDiff.Compare(hostShot, parkedShot, 0);
                    string line = hostName + " vs " + parkedName + ": " + ShotDiff.Format(result);
                    output.WriteLine(line);
                    if (result.Kind is not ShotDiffKind.Same)
                    {
                        different.Add(line);
                    }
                }
            }

            Assert.True(different.Count is 0, string.Join('\n', different));
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    // A host of its own, started with the variable set (or removed) in this process, opens the screen and shoots the
    // element; the picture is copied into the scratch folder before the host goes.
    private static async Task<string> HostShotAsync(string scratch, string name, string? desktop)
    {
        string? original = Environment.GetEnvironmentVariable(Desktop);
        Environment.SetEnvironmentVariable(Desktop, desktop);
        try
        {
            await using LabHost lab = await LabHost.StartAsync(login: true, withBuild: false, acuui: true);
            HostReply open = await lab.AskAsync("probe", "open", Screen);
            Assert.True(open.Code is 0, "open: " + open.Line);
            HostReply shot = await lab.AskAsync("probe", "shot", Element);
            Match match = ShotLine.Match(shot.Line);
            Assert.True(shot.Code is 0 && match.Success, "shot: " + shot.Line);
            string copy = Path.Combine(scratch, name + ".png");
            File.Copy(match.Groups["path"].Value, copy);
            return copy;
        }
        finally
        {
            Environment.SetEnvironmentVariable(Desktop, original);
        }
    }

    // The parkDir of the probe: the shipped template, the packed package in a folder feed, and one parked test that
    // opens the screen and shoots the element without a baseline, so its picture stays beside it as received.
    [SupportedOSPlatform("linux")]
    private async Task<(string ParkDir, Dictionary<string, string?> Environment)> PrepareAsync(string scratch)
    {
        string repository = ParkedTemplate.FindRepositoryRoot();
        string parkDir = Directory.CreateDirectory(Path.Combine(scratch, "park"), OwnerOnly).FullName;
        string feed = Directory.CreateDirectory(Path.Combine(scratch, "feed")).FullName;
        await ParkedPackage.PackAsync(repository, feed, output);
        await ParkedTemplate.WriteAsync(repository, ParkedPackage.PackageVersion, parkDir);
        await File.WriteAllTextAsync(
            Path.Combine(parkDir, "nuget.config"), ParkedPackage.OfflineConfig(feed), TestContext.Current.CancellationToken);
        string parked = Directory.CreateDirectory(Path.Combine(parkDir, "parked")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(parked, "Probe.cs"),
            "#pragma warning disable IDE0130\nusing NUnit.Framework;\nusing Uicheck.Testing;\n\nnamespace Parked;\n\n"
            + "[TestFixture]\n[Category(\"" + Screen + "\")]\npublic sealed class Probe : ParkedTest\n{\n"
            + "    protected override string Site => \"lab\";\n\n    [Test]\n    public async Task ShotAsync()\n    {\n"
            + "        await OpenAsync(\"" + Screen + "\");\n        await ExpectShotAsync(\"" + Element + "\", \"step1\");\n"
            + "    }\n}\n",
            TestContext.Current.CancellationToken);
        string config = Directory.CreateDirectory(Path.Combine(scratch, "config")).FullName;
        await File.WriteAllTextAsync(
            Path.Combine(config, "sites.json"), ParkedPackage.SitesJson(_lab.Fixture.BaseAddress), TestContext.Current.CancellationToken);

        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["UICHECK_CONFIG_DIR"] = config,
            ["UICHECK_STATE_DIR"] = _lab.StateRoot,
            ["UICHECK_SITE"] = null,
            ["PLAYWRIGHT_BROWSERS_PATH"] = ParkedPackage.BrowsersPath(),
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["NUGET_PACKAGES"] = Path.Combine(scratch, "nuget-packages"),
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        ChildRun.Result restore = await ParkedPackage.DotnetAsync(parkDir, environment, output, "restore", "Parked.csproj");
        Assert.True(restore.Code is 0, restore.Output);
        return (parkDir, environment);
    }

    // One `dotnet test` of the probe with the variable set (or removed) for the child: it fails for want of a baseline
    // and leaves its picture as received, which is moved into the scratch folder.
    private async Task<string> ParkedShotAsync(
        string scratch, string parkDir, Dictionary<string, string?> environment, string name, string? desktop)
    {
        Dictionary<string, string?> child = new(environment, StringComparer.Ordinal) { [Desktop] = desktop };
        ChildRun.Result run = await ParkedPackage.DotnetAsync(
            parkDir, child, output, "test", "Parked.csproj", "-m:1", "--logger", "console;verbosity=normal");
        string received = Path.Combine(parkDir, "parked", "Probe.step1.received.png");
        Assert.True(File.Exists(received), "the parked test left no picture:\n" + run.Output);
        string copy = Path.Combine(scratch, name + ".png");
        File.Move(received, copy);
        return copy;
    }
}
