#Requires -Version 5.1
<#
.SYNOPSIS
  The Windows acceptance harness of uicheck: the 40 items of docs/cases/0001-uicheck/windows-run.md the test suite
  does not cover. See README.md beside this file.
.PARAMETER Uicheck
  The path of uicheck.exe.
.PARAMETER Work
  A scratch folder (made if missing; not inside a git work tree; best under the user's profile, e.g.
  %LOCALAPPDATA%\uicwa). results.tsv is appended there.
.PARAMETER Part
  own (non-elevated), elevated (an elevated shell), console (non-elevated). Run own first: it makes the scene the
  others reuse.
.PARAMETER LabHost
  Optional: a built fixture host (Uicheck.WindowsAcceptance.Host.dll, or the folder that holds it). Without it the
  harness builds the host into <Work>\bin\host, with --no-restore when the project is restored already.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Uicheck,
    [Parameter(Mandatory = $true)][string]$Work,
    [Parameter(Mandatory = $true)][ValidateSet('own', 'elevated', 'console')][string]$Part,
    [string]$Repo = '',
    [string]$DotnetRoot = $(if ($env:DOTNET_ROOT) { $env:DOTNET_ROOT } else { 'C:\dotnet' }),
    [string]$MinGit = 'C:\tools\mingit\cmd',
    [string]$LabHost = ''
)

Set-StrictMode -Version 1.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Windows PowerShell 5.1 leaves $PSScriptRoot empty in a param() default: the script's folder is taken here.
$here = $PSScriptRoot
if (-not $here) { $here = Split-Path -Parent $MyInvocation.MyCommand.Path }
if (-not $Repo) { $Repo = Join-Path $here '..\..' }

$script:UicheckExe = [IO.Path]::GetFullPath($Uicheck)
$script:Work = [IO.Path]::GetFullPath($Work)
$script:Repo = [IO.Path]::GetFullPath($Repo)
$script:DotnetRoot = $DotnetRoot
$script:MinGit = $MinGit
$script:LabHostGiven = $LabHost

$lib = Join-Path $here 'lib'
$script:LibDir = $lib
. (Join-Path $lib 'common.ps1')
. (Join-Path $lib 'scene.ps1')
. (Join-Path $lib 'own-state.ps1')
. (Join-Path $lib 'own-park.ps1')
. (Join-Path $lib 'elevated.ps1')
. (Join-Path $lib 'console.ps1')

[void][IO.Directory]::CreateDirectory($script:Work)
Initialize-Paths
# results.tsv is appended across runs: each part starts with a header line, so the runs can be told apart.
Write-Result ('#part:' + $Part) 'START' ((Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz') + ' uicheck=' + $script:UicheckExe + ' elevated=' + (Test-Elevated))

$items = @{
    own = @('1', '2', '7', '8', '9', '10', '11', '12', '23', '25', '26', '27', '28', '29', '34', '36', '37', '39', '42', '43', '44',
        '45w', '47', '48', '49', '55', '56', '57', '58', '64', '65', '66', '67', '68', '70', '72w', '73w')
    elevated = @('13', '14', '15', '16', '35', '45o', '71', '72o', '73o')
    console = @('30', '31', '33', '50', '51', '52')
}

# The host reset, run as the user who owns the state (the state folders are the user's alone, so the elevated part
# runs it through Invoke-AsUser): for every scene site with a host.pid, `uicheck --site <s> stop`, then a wait of up
# to 30 s for host.pid to go (or its process to end); a host still up then is killed. One line out; exit 1 when a
# host stays.
$script:ResetHostsScript = @'
param([string]$Uicheck, [string]$StateRoot, [string]$Sites)
$ErrorActionPreference = 'Continue'
$seen = @(); $stuck = $false
foreach ($site in $Sites.Split(',')) {
    $file = Join-Path (Join-Path $StateRoot $site) 'host.pid'
    if (-not (Test-Path -LiteralPath $file)) { continue }
    $id = 0
    try {
        $stream = [IO.File]::Open($file, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try { $reader = New-Object System.IO.StreamReader($stream); [void][int]::TryParse($reader.ReadToEnd().Trim(), [ref]$id) } finally { $stream.Dispose() }
    } catch { }
    $said = @(& $Uicheck --site $site stop 2>&1 | ForEach-Object { [string]$_ } | Where-Object { $_.Trim().Length -gt 0 })
    $code = $LASTEXITCODE
    $line = ''
    if ($said.Count -gt 0) { $line = $said[0].Trim() }
    $deadline = (Get-Date).AddSeconds(30)
    while ((Test-Path -LiteralPath $file) -and $id -gt 0 -and (Get-Process -Id $id -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 500 }
    $alive = $id -gt 0 -and (Test-Path -LiteralPath $file) -and $null -ne (Get-Process -Id $id -ErrorAction SilentlyContinue)
    $killed = ''
    if ($alive) {
        & taskkill.exe /F /T /PID $id 2>&1 | Out-Null
        Start-Sleep -Seconds 2
        $alive = $null -ne (Get-Process -Id $id -ErrorAction SilentlyContinue)
        $killed = ' killed'
        if ($alive) { $stuck = $true }
    }
    $seen += $site + ':' + $id + ' stop exit=' + $code + ' "' + $line + '"' + $killed + ' alive=' + $alive
}
if ($seen.Count -eq 0) { 'no host.pid in any scene site' } else { $seen -join '; ' }
if ($stuck) { exit 1 }
exit 0
'@

# Stops the warm host of every scene site and waits for its host.pid to go: a host keeps the sites.json (the fixture
# port) it started with, and each part starts its fixture on a new port and rewrites sites.json. Run at the start of
# every part, after the part's sites.json and at its end.
function Reset-Hosts([string]$When, [switch]$AsUser) {
    try {
        [void](New-Dir $script:TaskDir)
        $file = Join-Path $script:TaskDir 'reset-hosts.ps1'
        [IO.File]::WriteAllText($file, $script:ResetHostsScript, $script:Utf8)
        $ps = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        $a = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $file, $script:UicheckExe, $script:StateRoot, ($script:SiteNames -join ','))
        if ($AsUser) { $r = Invoke-AsUser $ps $a $script:UicEnv 900 } else { $r = Invoke-Exe $ps $a $script:UicEnv 900 }
        Write-Setup ('hosts-' + $When) ($r.Code -eq 0) ($r.Line + $(if ($r.Code -ne 0) { ' (' + (Show-Run $r) + ')' } else { '' }))
    } catch {
        Write-Setup ('hosts-' + $When) $false ('harness error: ' + $_.Exception.Message)
    }
}

function Invoke-OwnPart {
    if (Test-Elevated) { Skip-All $items.own 'the own part must run non-elevated (start it through a /RL LIMITED task)'; return }
    # The hosts of an earlier run on this scene hold files in it: stopped before it is deleted.
    if (Test-Path -LiteralPath $script:Scene) { Reset-Hosts 'start'; Remove-Tree $script:Scene }
    foreach ($d in @($script:Scene, $script:Config, $script:StateRoot, $script:Park, $script:Bin)) { [void](New-Dir $d) }
    Build-Ctl
    Invoke-Check '1' { Item1 }
    Invoke-Check '2' { Item2 }
    Start-Lab
    try {
        Write-Sites
        Reset-Hosts 'sites'
        if (-not (Invoke-Login)) { Skip-All ($items.own | Where-Object { $_ -ne '1' -and $_ -ne '2' }) 'no login of lab (setup:login)'; return }
        Invoke-Check '7' { Item7 }
        Invoke-Check '8' { Item8 }
        Invoke-Check '9' { Item9 }
        Invoke-Check '25' { Item25 }
        Invoke-Check '29' { Item29 }
        Invoke-Check '26' { Item26 }
        Invoke-Check '27' { Item27 }
        Invoke-Check '28' { Item28 }
        Invoke-Check '36' { Item36 }
        Invoke-Check '66' { Item66 }
        Invoke-Check '10' { Item10 }
        Invoke-Check '11' { Item11 }
        Invoke-Check '12' { Item12 }
        Invoke-Check '23' { Item23 }
        Invoke-Check '73w' { Item73Writable }
        Invoke-Check '34' { Item34 }
        $parkItems = @('37', '39', '42', '43', '44', '45w', '70', '47', '48', '57', '55', '56', '67', '68', '72w', '49', '58')
        if (-not (Invoke-SevenSteps)) { Skip-All $parkItems 'no journal of the 7 steps (setup:seven)' }
        else {
            Invoke-Check '37' { Item37 }
            Invoke-Check '39' { Item39 }
            Invoke-Check '42' { Item42 }
            Invoke-Check '43' { Item43 }
            Invoke-Check '44' { Item44 }
            Invoke-Check '45w' { Item45Writable }
            Invoke-Check '70' { Item70 }
            $project = $false
            try { $project = Build-ParkProject } catch { Write-Setup 'park-project' $false ('harness error: ' + $_.Exception.Message) }
            if (-not $project) { Skip-All @('47', '48', '57', '55', '56', '67', '68', '72w', '49', '58') 'no park project (setup:park-project)' }
            else {
                [IO.File]::WriteAllText($script:ReadyFile, 'ready', $script:Utf8)
                try { Items47-48-57 } catch { foreach ($i in @('47', '48', '57')) { Write-Result $i 'FAIL' ('harness error: ' + $_.Exception.Message) } }
                Invoke-Check '55' { Item55 }
                Invoke-Check '56' { Item56 }
                Invoke-Check '67' { Item67 }
                Invoke-Check '68' { Item68 }
                Invoke-Check '72w' { Item72Writable }
                Invoke-Check '49' { Item49 }
                Invoke-Check '58' { Item58 }
            }
        }
        Invoke-Check '64' { Item64 }
        Invoke-Check '65' { Item65 }
    } finally {
        Reset-Hosts 'end'
        Stop-Lab
    }
}

function Invoke-ElevatedPart {
    if (-not (Test-Elevated)) { Skip-All $items.elevated 'the elevated part must run in an elevated shell'; return }
    if (-not (Test-SceneReady)) { Skip-All $items.elevated 'no scene: run -Part own first with the same -Work'; return }
    Build-Ctl
    Reset-Hosts 'start' -AsUser
    Start-Lab
    try {
        Write-Sites
        Reset-Hosts 'sites' -AsUser
        Invoke-Check '15' { Item15 }
        if (-not (Invoke-Login -AsUser)) { Skip-All ($items.elevated | Where-Object { $_ -ne '15' }) 'no login of lab as the user (setup:login)'; return }
        Invoke-Check '13' { Item13 }
        Invoke-Check '14' { Item14 }
        Invoke-Check '16' { Item16 }
        Invoke-Check '45o' { Item45Owner }
        Invoke-Check '72o' { Item72Owner }
        Invoke-Check '73o' { Item73Owner }
        Invoke-Check '35' { Item35 }
        Invoke-Check '71' { Item71 }
    } finally {
        Reset-Hosts 'end' -AsUser
        Stop-Lab
    }
}

function Invoke-ConsolePart {
    if (Test-Elevated) { Skip-All $items.console 'the console part must run non-elevated'; return }
    if (-not (Test-SceneReady)) { Skip-All $items.console 'no scene: run -Part own first with the same -Work'; return }
    Build-Ctl
    Reset-Hosts 'start'
    Start-Lab
    try {
        Write-Sites
        Reset-Hosts 'sites'
        if (-not (Invoke-Login)) { Skip-All $items.console 'no login of lab (setup:login)'; return }
        Invoke-Check '30' { Item30 }
        Invoke-Check '31' { Item31 }
        Invoke-Check '33' { Item33 }
        Invoke-Check '50' { Item50 }
        Invoke-Check '51' { Item51 }
        Invoke-Check '52' { Item52 }
    } finally {
        Reset-Hosts 'end'
        Stop-Lab
    }
}

if (-not (Test-Path -LiteralPath $script:UicheckExe)) { Skip-All $items[$Part] ('no uicheck at ' + $script:UicheckExe); exit 1 }
$tree = Find-GitWorkTree $script:Work
if ($tree) { Skip-All $items[$Part] ('-Work lies inside the git work tree ' + $tree + ' (uicheck refuses a state there)'); exit 1 }

try {
    switch ($Part) {
        'own' { Invoke-OwnPart }
        'elevated' { Invoke-ElevatedPart }
        'console' { Invoke-ConsolePart }
    }
} catch {
    Write-Result ('part:' + $Part) 'FAIL' ('harness error: ' + $_.Exception.Message + ' (line ' + $_.InvocationInfo.ScriptLineNumber + ')')
    exit 1
}
exit 0
