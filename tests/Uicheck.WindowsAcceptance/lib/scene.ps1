# The scene of acceptance.ps1: the lab site (the fixture host), sites.json, the state root, the login and the park
# project. -Part own makes it under <Work>\scene and keeps it; -Part elevated and -Part console reuse it.

function Initialize-Paths {
    $script:Scene = Join-Path $script:Work 'scene'
    $script:Bin = Join-Path $script:Work 'bin'
    $script:TaskDir = Join-Path $script:Work 't'
    $script:CtlExe = Join-Path $script:Bin 'uicwa-ctl.exe'
    $script:HostDir = Join-Path $script:Bin 'host'
    $script:Config = Join-Path $script:Scene 'config'
    $script:SitesFile = Join-Path $script:Config 'sites.json'
    $script:StateRoot = Join-Path $script:Scene 'state'
    $script:LabState = Join-Path $script:StateRoot 'lab'
    $script:Park = Join-Path $script:Scene 'park'
    $script:Feed = Join-Path $script:Scene 'feed'
    $script:ReadyFile = Join-Path $script:Scene 'ready'
    $script:ResultsFile = Join-Path $script:Work 'results.tsv'
    $script:LabProcess = $null
    $script:LastLinkOutput = ''
    $script:PackageVersion = '0.0.0-dirty'
    $script:UserSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $script:UserName = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $script:Dotnet = Join-Path $script:DotnetRoot 'dotnet.exe'
    # The sites of sites.json: lab holds the parkDir; the others are state directories the items plant things in.
    $script:SiteNames = @('lab', 'jx', 'jd', 'p26', 'c30', 'c31', 'c33', 'e13', 'e14', 'e15', 'e16', 'u35')
    $path = $script:DotnetRoot + ';' + $env:PATH
    if (Test-Path -LiteralPath $script:MinGit) { $path = $script:DotnetRoot + ';' + $script:MinGit + ';' + $env:PATH }
    $script:UicEnv = @{
        UICHECK_CONFIG_DIR = $script:Config; UICHECK_STATE_DIR = $script:StateRoot; UICHECK_SITE = $null
        UICHECK_TEST_HEADLESS_LOGIN = $null; UICHECK_TRACE_DIR = $null; PLAYWRIGHT_BROWSERS_PATH = $null
        NODE_OPTIONS = $null; CLAUDE_CONFIG_DIR = $null; PATH = $path; DOTNET_ROOT = $script:DotnetRoot
        DOTNET_NOLOGO = '1'; DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    }
    $script:DotnetEnv = @{ MSBUILDDISABLENODEREUSE = '1'; DOTNET_NOLOGO = '1'; DOTNET_CLI_TELEMETRY_OPTOUT = '1'; PATH = $path; DOTNET_ROOT = $script:DotnetRoot }
}

function Write-Setup([string]$Name, [bool]$Ok, [string]$Seen) {
    if ($Ok) { Write-Result ('setup:' + $Name) 'PASS' $Seen } else { Write-Result ('setup:' + $Name) 'FAIL' $Seen }
}

# The arguments of a build or pack of a project of the repository: --no-restore when the project is restored already
# (obj\project.assets.json), so that a machine without the repository's private feed builds without a restore (whose
# NuGet audit fails there with NU1900). A machine without the feed that must restore sets NuGetAudit=false (README).
function Get-NoRestore([string]$Project) {
    if (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $Project) 'obj\project.assets.json')) { return @('--no-restore') }
    @()
}

# The fixture host: the one -LabHost names, else built once into <Work>\bin\host; started, its base URL read from its
# first line.
function Start-Lab {
    $dll = Join-Path $script:HostDir 'Uicheck.WindowsAcceptance.Host.dll'
    if ($script:LabHostGiven) {
        $dll = [IO.Path]::GetFullPath($script:LabHostGiven)
        if ([IO.Directory]::Exists($dll)) { $dll = Join-Path $dll 'Uicheck.WindowsAcceptance.Host.dll' }
        if (-not (Test-Path -LiteralPath $dll)) { throw ('-LabHost: no ' + $dll) }
    } elseif (-not (Test-Path -LiteralPath $dll)) {
        $project = Join-Path $script:Repo 'tests\Uicheck.WindowsAcceptance\Uicheck.WindowsAcceptance.Host\Uicheck.WindowsAcceptance.Host.csproj'
        $noRestore = @(Get-NoRestore $project)
        $b = Invoke-Exe $script:Dotnet (@('build', $project, '-c', 'Release', '-o', $script:HostDir) + $noRestore) $script:DotnetEnv 900 $script:Repo
        if ($b.Code -ne 0 -or -not (Test-Path -LiteralPath $dll)) {
            throw ('the fixture host did not build (' + (($noRestore + @('with a restore'))[0]) + '; or pass -LabHost): ' + (Show-Run $b) + ' ' + $b.Out.Substring([Math]::Max(0, $b.Out.Length - 400)))
        }
    }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:Dotnet
    $psi.Arguments = Join-WinArgs @($dll)
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = Split-Path -Parent $dll
    $script:LabProcess = [System.Diagnostics.Process]::Start($psi)
    $line = $script:LabProcess.StandardOutput.ReadLineAsync()
    if (-not $line.Wait(90000) -or -not $line.Result) { throw 'the fixture host printed no base URL in 90 s' }
    $script:BaseUrl = $line.Result.Trim()
    $script:Origin = ([Uri]$script:BaseUrl).GetLeftPart([UriPartial]::Authority)
    Write-Setup 'lab' $true ('fixture host pid=' + $script:LabProcess.Id + ' ' + $script:BaseUrl)
}

function Stop-Lab {
    if ($script:LabProcess -and -not $script:LabProcess.HasExited) { $script:LabProcess.Kill(); [void]$script:LabProcess.WaitForExit(10000) }
}

# sites.json (the shape of the tests: ParkedPackage.SitesJson, RunExitScene): every site on the lab with the acuui
# layer, the login URL that signs in by itself and the probe #signed-in; lab with the parkDir given.
function Write-Sites([string]$ParkDir = $script:Park, [string]$ConfigDir = $script:Config, [string[]]$Names = $script:SiteNames) {
    $sites = [ordered]@{}
    foreach ($name in $Names) {
        $site = [ordered]@{ baseUrl = $script:Origin; layer = 'acuui'; loginUrl = '/__login/auto'; loginProbe = [ordered]@{ url = '/__login/home'; selector = '#signed-in' } }
        if ($name -eq 'lab' -and $ParkDir) { $site['parkDir'] = $ParkDir }
        $sites[$name] = $site
    }
    [void](New-Dir $ConfigDir)
    [IO.File]::WriteAllText((Join-Path $ConfigDir 'sites.json'), (([ordered]@{ sites = $sites }) | ConvertTo-Json -Depth 6), $script:Utf8)
}

# The login of lab without a window (LoginCommand.cs:23,103-108: the test variable opens --headless).
function Invoke-Login([switch]$AsUser) {
    $a = @('login', 'lab', '--headless')
    $e = @{ UICHECK_TEST_HEADLESS_LOGIN = '1' }
    if ($AsUser) { $r = UicUser $a $e 300 } else { $r = Uic $a $e 300 }
    $ok = $r.Code -eq 0 -and $r.Line -eq 'login saved: lab'
    Write-Setup 'login' $ok (Show-Run $r)
    $ok
}

# The 7 steps of the lab check (RunExitScene.SevenStepsAsync) in the session "seven", through the CLI.
function Invoke-SevenSteps {
    $steps = @(@('open', 'SO301000'), @('set', 'Order.Description', 'lab check'), @('act', 'save'), $null,
        @('net', '*save*', 'status'), @('get', 'Details'), @('cache'), @('shot', 'Order.OrderNbr'))
    foreach ($step in $steps) {
        if ($null -eq $step) { Start-Sleep -Seconds 1; continue }
        $r = Uic (@('--site', 'lab', '--session', 'seven') + $step) @{} 180
        if ($r.Code -ne 0) { Write-Setup 'seven' $false (($step -join ' ') + ': ' + (Show-Run $r)); return $false }
    }
    Write-Setup 'seven' $true 'the 7 steps of the lab check answered exit 0'
    $true
}

# The five files of parked-template/ as scripts/parked-template.sh writes them, for the package version.
function Write-ParkTemplate([string]$Out) {
    $source = Join-Path $script:Repo 'tests\Uicheck.Parked.Template\Uicheck.Parked.Template.csproj'
    $props = [IO.File]::ReadAllLines((Join-Path $script:Repo 'Directory.Packages.props'))
    $kept = New-Object System.Collections.Generic.List[string]
    $skipping = $false
    foreach ($line in [IO.File]::ReadAllLines($source)) {
        if ($skipping) { if ($line.Contains('<!-- in-repo: end -->')) { $skipping = $false }; continue }
        if ($line.Contains('<!-- in-repo: begin -->')) { $skipping = $true; continue }
        $m = [regex]::Match($line, '^( *)<!-- shipped: (.*) -->$')
        if ($m.Success) { $line = $m.Groups[1].Value + $m.Groups[2].Value }
        $kept.Add($line)
    }
    $csproj = ($kept -join "`n") + "`n"
    if ($csproj -match 'in-repo|shipped:') { throw 'the template keeps a marker' }
    $pins = ''
    foreach ($id in @('Microsoft.Playwright', 'Microsoft.Playwright.NUnit', 'NUnit', 'NUnit3TestAdapter', 'Microsoft.NET.Test.Sdk')) {
        $pin = $null
        foreach ($p in $props) {
            $m = [regex]::Match($p, '^ *<PackageVersion Include="' + [regex]::Escape($id) + '" Version="(\[[^"]*\])" */>')
            if ($m.Success) { $pin = $m.Groups[1].Value }
        }
        if (-not $pin) { throw ('Directory.Packages.props has no exact pin of ' + $id) }
        $pins += '    <PackageVersion Include="' + $id + '" Version="' + $pin + '" />' + "`n"
    }
    $packages = "<Project>`n`n" +
        '  <!-- The pins of uicheck ' + $script:PackageVersion + ": the packages a parked test uses, and Uicheck.Testing from the folder`n" +
        "       feed of nuget.config. -->`n  <PropertyGroup>`n    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>`n" +
        "    <CentralPackageVersionOverrideEnabled>false</CentralPackageVersionOverrideEnabled>`n" +
        "    <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>`n  </PropertyGroup>`n`n  <ItemGroup>`n" +
        '    <PackageVersion Include="Uicheck.Testing" Version="[' + $script:PackageVersion + ']" />' + "`n" + $pins + "  </ItemGroup>`n`n</Project>`n"
    [IO.File]::WriteAllText((Join-Path $Out 'Parked.csproj'), $csproj, $script:Utf8)
    [IO.File]::WriteAllText((Join-Path $Out 'Directory.Packages.props'), $packages, $script:Utf8)
    [IO.File]::WriteAllText((Join-Path $Out 'nuget.config'), $script:ShippedNuGetConfig, $script:Utf8)
    foreach ($stop in @('Directory.Build.props', 'Directory.Build.targets')) {
        [IO.File]::WriteAllText((Join-Path $Out $stop), ('<!-- Stops the upward search of MSBuild: no ' + $stop + " of a parent folder adds anything to Parked.csproj. -->`n<Project />`n"), $script:Utf8)
    }
}

$script:ShippedNuGetConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <!-- Uicheck.Testing comes from the folder packages/ beside this file (copy the .nupkg of the release
       there) and from nowhere else; every other package from nuget.org. -->
  <packageSources>
    <clear />
    <add key="uicheck" value="packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="uicheck">
      <package pattern="Uicheck.Testing" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
"@ -replace "`r`n", "`n"

# The offline config of a test restore (ParkedPackage.OfflineConfig): the folder feed and the global packages folder.
function Get-OfflineNuGetConfig([string]$FeedDir) {
    $machine = $env:NUGET_PACKAGES
    if (-not $machine) { $machine = Join-Path $env:USERPROFILE '.nuget\packages' }
    "<?xml version=`"1.0`" encoding=`"utf-8`"?>`n<configuration>`n  <packageSources>`n    <clear />`n" +
        "    <add key=`"uicheck`" value=`"$FeedDir`" />`n    <add key=`"machine`" value=`"$machine`" />`n  </packageSources>`n" +
        "  <packageSourceMapping>`n    <clear />`n    <packageSource key=`"uicheck`">`n      <package pattern=`"Uicheck.Testing`" />`n" +
        "    </packageSource>`n    <packageSource key=`"machine`">`n      <package pattern=`"*`" />`n    </packageSource>`n" +
        "  </packageSourceMapping>`n</configuration>`n"
}

# The park project after the park of item 37 (RunExitScene.PrepareAsync): the accept (pending -> parked), the pack of
# Uicheck.Testing as release.sh packs it, the template, the package in packages/, one restore into the package folder
# of the site (offline first, nuget.org if that fails), then the shipped nuget.config again.
function Build-ParkProject {
    $pending = Join-Path $script:Park 'parked\pending'
    foreach ($f in @(Get-ChildItem -LiteralPath $pending -File)) { Move-Item -LiteralPath $f.FullName -Destination (Join-Path $script:Park 'parked') }
    [void](New-Dir $script:Feed)
    $nupkg = Join-Path $script:Feed ('Uicheck.Testing.' + $script:PackageVersion + '.nupkg')
    if (-not (Test-Path -LiteralPath $nupkg)) {
        $project = Join-Path $script:Repo 'src\Uicheck.Testing\Uicheck.Testing.csproj'
        $pack = Invoke-Exe $script:Dotnet (@('pack', $project, '-c', 'Release', '-p:Version=0.0.0', '-p:ContinuousIntegrationBuild=true',
            '-p:SatelliteResourceLanguages=en', ('-p:PackageVersion=' + $script:PackageVersion), '-o', $script:Feed) + @(Get-NoRestore $project)) $script:DotnetEnv 900 $script:Repo
        if ($pack.Code -ne 0 -or -not (Test-Path -LiteralPath $nupkg)) { Write-Setup 'pack' $false (Show-Run $pack); return $false }
    }
    Write-ParkTemplate $script:Park
    $packages = New-Dir (Join-Path $script:Park 'packages')
    Copy-Item -LiteralPath $nupkg -Destination $packages -Force
    $restoreEnv = Merge-Env $script:DotnetEnv @{ NUGET_PACKAGES = (Join-Path $script:LabState 'packages') }
    $config = Join-Path $script:Park 'nuget.config'
    [IO.File]::WriteAllText($config, (Get-OfflineNuGetConfig $packages), $script:Utf8)
    $restore = Invoke-Exe $script:Dotnet @('restore', 'Parked.csproj') $restoreEnv 900 $script:Park
    $how = 'offline'
    if ($restore.Code -ne 0) {
        [IO.File]::WriteAllText($config, $script:ShippedNuGetConfig, $script:Utf8)
        $restore = Invoke-Exe $script:Dotnet @('restore', 'Parked.csproj') $restoreEnv 900 $script:Park
        $how = 'nuget.org'
    }
    [IO.File]::WriteAllText($config, $script:ShippedNuGetConfig, $script:Utf8)
    Remove-Tree (Join-Path $script:Park 'obj')
    $ok = $restore.Code -eq 0 -and (Test-Path -LiteralPath (Join-Path $script:Park 'packages.lock.json'))
    Write-Setup 'park-project' $ok ('restore (' + $how + '): ' + (Show-Run $restore))
    $ok
}

function Test-SceneReady { Test-Path -LiteralPath $script:ReadyFile }

# The parked test of the kill, close and Ctrl+C items (49, 50, 51, 52): LabCheck alone ends in 12-18 s, before the
# harness can act. SlowCheck opens the lab page (so the test exe, node and the browser run) and keeps the page busy
# for 240 s; the item removes it in its finally. Its name sorts after LabCheck, its category is LabCheck's.
$script:SlowCheckSeconds = 240
function Write-SlowCheck {
    $ms = [string]($script:SlowCheckSeconds * 1000)
    Write-Parked 'SlowCheck.cs' ("using NUnit.Framework;`nusing Uicheck.Testing;`n`nnamespace Parked;`n`n[TestFixture]`n[Category(`"SO301000`")]`n" +
        "public sealed class SlowCheck : ParkedTest`n{`n    protected override string Site => `"lab`";`n`n    [Test]`n" +
        "    public async Task SlowCheckAsync()`n    {`n        await OpenAsync(`"SO301000`");`n" +
        "        await Page.EvaluateAsync(`"() => new Promise(resolve => setTimeout(resolve, $ms))`");`n    }`n}`n")
}

# The newest run directory of lab, or null.
function Get-RunDirs {
    $runs = Join-Path $script:LabState 'runs'
    if (-not (Test-Path -LiteralPath $runs)) { return @() }
    @(Get-ChildItem -LiteralPath $runs -Directory | Sort-Object Name)
}

# The run of every accepted test of lab, waited for.
function Invoke-Run([int]$TimeoutSec = 1200) {
    $script:RunsStarted++
    Uic @('--site', 'lab', 'run', '--all', '--timeout-seconds', '900') @{} $TimeoutSec
}

$script:RunLine = '^\d+ tests: \d+ passed \d+ failed \d+ skipped screens=\d+ fresh=(yes|unknown|allowed) \d+s'
