# -Part console (non-elevated): uicheck in a console of its own, started by uicwa-ctl.exe launch in a new classic
# console (conhost.exe, so no terminal application takes the window); Ctrl+C / Ctrl+Break through
# GenerateConsoleCtrlEvent after AttachConsole, a close through WM_CLOSE to the console window.

# Starts <exe> <args> in its own console; returns the folder of the launch (cmd.txt, pid, out.txt, err.txt, code).
function Start-InConsole([string[]]$A, [bool]$Hold, [hashtable]$Vars = @{}) {
    $dir = New-Dir (Join-Path $script:Work ('c-' + [guid]::NewGuid().ToString('N').Substring(0, 8)))
    $lines = @($script:UicheckExe, (Join-WinArgs $A), $(if ($Hold) { '1' } else { '0' }))
    $all = Merge-Env $script:UicEnv $Vars
    foreach ($k in $all.Keys) { if ($null -eq $all[$k]) { $lines += ($k + '=') } else { $lines += ($k + '=' + $all[$k]) } }
    [IO.File]::WriteAllLines((Join-Path $dir 'cmd.txt'), $lines, $script:Utf8)
    $conhost = Join-Path $env:SystemRoot 'System32\conhost.exe'
    if (Test-Path -LiteralPath $conhost) {
        $null = Start-Process -FilePath $conhost -ArgumentList ((ConvertTo-WinArg $script:CtlExe) + ' launch ' + (ConvertTo-WinArg $dir)) -PassThru
    } else {
        $null = Start-Process -FilePath $script:CtlExe -ArgumentList ('launch ' + (ConvertTo-WinArg $dir)) -PassThru
    }
    if (-not (Wait-Until { (Test-Path -LiteralPath (Join-Path $dir 'launcher.pid')) -and (Test-Path -LiteralPath (Join-Path $dir 'pid')) } 60)) { throw 'the console launcher did not start' }
    $dir
}

function Get-LaunchPid([string]$Dir, [string]$Name) { [int]([IO.File]::ReadAllText((Join-Path $Dir $Name)).Trim()) }

function Get-LaunchResult([string]$Dir) {
    $code = -1
    if (Test-Path -LiteralPath (Join-Path $Dir 'code')) { $code = [int]([IO.File]::ReadAllText((Join-Path $Dir 'code')).Trim()) }
    $out = ''; $err = ''
    if (Test-Path -LiteralPath (Join-Path $Dir 'out.txt')) { $out = [IO.File]::ReadAllText((Join-Path $Dir 'out.txt')) }
    if (Test-Path -LiteralPath (Join-Path $Dir 'err.txt')) { $err = [IO.File]::ReadAllText((Join-Path $Dir 'err.txt')) }
    New-RunResult $code $out $err $false
}

function Stop-Launch([string]$Dir) {
    if (-not $Dir -or -not (Test-Path -LiteralPath $Dir)) { return }
    [IO.File]::WriteAllText((Join-Path $Dir 'release'), 'x')
    foreach ($n in @('pid', 'launcher.pid')) {
        if (Test-Path -LiteralPath (Join-Path $Dir $n)) {
            $id = Get-LaunchPid $Dir $n
            $null = Wait-Until { $null -eq (Get-Process -Id $id -ErrorAction SilentlyContinue) } 10
            if (Get-Process -Id $id -ErrorAction SilentlyContinue) { $null = Invoke-Exe 'taskkill.exe' @('/F', '/T', '/PID', [string]$id) @{} 30 }
        }
    }
    Remove-Tree $Dir
}

# 30. With a warm host, Ctrl+C or Ctrl+Break in the console that started it, then ping -> the same pid.
#     (Program.cs:444,465,525-534) Both, one after the other, to the console that held the ping that started the host.
function Item30 {
    $null = Uic @('--site', 'c30', 'stop') @{} 60
    $dir = $null
    try {
        $dir = Start-InConsole @('--site', 'c30', 'ping') $true
        if (-not (Wait-Until { Test-Path -LiteralPath (Join-Path $dir 'code') } 120)) { return Fail 'the ping in its console did not end' }
        $first = Get-LaunchResult $dir
        $a = Get-PingPid $first
        if ($null -eq $a) { return Fail ('ping in its console: ' + (Show-Run $first)) }
        $launcher = [string](Get-LaunchPid $dir 'launcher.pid')
        $c = Ctl @('ctrl', $launcher, '0'); Start-Sleep -Seconds 2
        $b = Ctl @('ctrl', $launcher, '1'); Start-Sleep -Seconds 2
        $r = Uic @('--site', 'c30', 'ping') @{} 120
        Verdict ($c.Line -eq 'sent' -and $b.Line -eq 'sent' -and (Get-PingPid $r) -eq $a) ('host ' + $a + '; ctrl+c ' + $c.Line + '; ctrl+break ' + $b.Line + '; ping after: ' + (Show-Run $r))
    } finally { Stop-Launch $dir; $null = Uic @('--site', 'c30', 'stop') @{} 60 }
}

# 31. Close the console that started the host; ping from a new console -> the same pid (inferred). (HostClient.cs:359-377)
function Item31 {
    $null = Uic @('--site', 'c31', 'stop') @{} 60
    $dir = $null
    try {
        $dir = Start-InConsole @('--site', 'c31', 'ping') $true
        if (-not (Wait-Until { Test-Path -LiteralPath (Join-Path $dir 'code') } 120)) { return Fail 'the ping in its console did not end' }
        $a = Get-PingPid (Get-LaunchResult $dir)
        $launcher = Get-LaunchPid $dir 'launcher.pid'
        $c = Ctl @('close', [string]$launcher)
        $closed = Wait-Until { $null -eq (Get-Process -Id $launcher -ErrorAction SilentlyContinue) } 20
        $r = Uic @('--site', 'c31', 'ping') @{} 120
        Verdict ($null -ne $a -and $closed -and (Get-PingPid $r) -eq $a) ('host ' + $a + '; close: ' + $c.Line + ' console gone=' + $closed + '; ping after: ' + (Show-Run $r))
    } finally { Stop-Launch $dir; $null = Uic @('--site', 'c31', 'stop') @{} 60 }
}

# 33 (Ctrl+C half). uicheck host --site demo (the hidden foreground host), then Ctrl+C -> it leaves, the lock is freed;
#     a second one while one runs -> `host already running (pid <n>)`. (Uicheck.Core/Host/HostServer.cs:184-190) "The
#     lock is freed": a ping after it starts a host of another pid.
function Item33 {
    $null = Uic @('--site', 'c33', 'stop') @{} 60
    $dir = $null
    try {
        $dir = Start-InConsole @('host', '--site', 'c33') $false
        $hostPid = Get-LaunchPid $dir 'pid'
        $up = Wait-Until { (Get-PingPid (Uic @('--site', 'c33', 'ping') @{} 60)) -eq $hostPid } 90 1000
        if (-not $up) { return Fail ('the foreground host ' + $hostPid + ' never answered a ping') }
        $second = Uic @('host', '--site', 'c33') @{} 60
        $already = ($second.Out + $second.Err) -match ('host already running \(pid ' + $hostPid + '\)')
        $c = Ctl @('ctrl', [string](Get-LaunchPid $dir 'launcher.pid'), '0')
        $left = Wait-Until { Test-Path -LiteralPath (Join-Path $dir 'code') } 60
        $r = Uic @('--site', 'c33', 'ping') @{} 120
        $newPid = Get-PingPid $r
        Verdict ($already -and $left -and $null -ne $newPid -and $newPid -ne $hostPid) (
            'second host: ' + (Show-Run $second) + '; ctrl+c ' + $c.Line + ' left=' + $left + ' (' + (Show-Run (Get-LaunchResult $dir)) + '); ping after: ' + (Show-Run $r))
    } finally { Stop-Launch $dir; $null = Uic @('--site', 'c33', 'stop') @{} 60 }
}

# A run of lab in its own console, its tree sampled every 1 s (the warm host pruned, Watch-RunTree) until every role
# of Roles is there or the run ends; returns @(dir, uicheck pid, the watch). SlowCheck (Write-SlowCheck) keeps the
# tests up long enough to act on.
function Start-ConsoleRun([string[]]$Roles) {
    $dir = Start-InConsole @('--site', 'lab', 'run', '--all', '--timeout-seconds', '900') $false
    $uicPid = Get-LaunchPid $dir 'pid'
    $codeFile = Join-Path $dir 'code'
    $w = Watch-RunTree $uicPid $Roles ({ Test-Path -LiteralPath $codeFile }.GetNewClosure()) 600
    @($dir, $uicPid, $w)
}

# 50. Ctrl+C during the build or the tests -> `stopped: run after <s>s, <d> of <t> tests done; killed` exit 4, printed
#     after the cleanup; a second Ctrl+C does not cut the cleanup short. (Uicheck/RunCommand.cs:22-23,87-150,
#     RunAnswer.cs:253-275) "After the cleanup": when the line is there, nothing of the run below uicheck runs and the
#     newest run folder holds no build and no home. The warm host the run starts (a uicheck.exe below it, with its own
#     node and browser) outlives a run by design: its tree (host.pid and below) is left out of "alive after".
# 51. Ctrl+Break during a run -> the same `stopped:` line (inferred). (RunCommand.cs:23)
function Test-ConsoleStop([string]$Event, [bool]$Twice) {
    $dir = $null
    Write-SlowCheck
    try {
        $started = Start-ConsoleRun @('dotnet')
        $dir = $started[0]; $w = $started[2]; $tree = @($w.Tree)
        if (-not $w.Ready) { return Fail ('the run ended (or 600 s passed) before its dotnet was seen: ' + (Show-Run (Get-LaunchResult $dir)) + '; names seen: ' + $w.Names) }
        $launcher = [string](Get-LaunchPid $dir 'launcher.pid')
        $c1 = Ctl @('ctrl', $launcher, $Event)
        $c2 = $null
        if ($Twice) { $c2 = Ctl @('ctrl', $launcher, $Event) }
        $ended = Wait-Until { Test-Path -LiteralPath (Join-Path $dir 'code') } 600
        $later = @(Get-RunTree (Get-LaunchPid $dir 'pid') $script:LabState)
        $hostIds = Get-HostTreeIds $script:LabState
        $alive = @(Remove-HostTree (Get-Alive (@($w.Seen) + $later)) $hostIds)
        $r = Get-LaunchResult $dir
        $newest = @(Get-RunDirs) | Select-Object -Last 1
        $clean = $null -ne $newest -and -not (Test-Path -LiteralPath (Join-Path $newest.FullName 'build')) -and -not (Test-Path -LiteralPath (Join-Path $newest.FullName 'home'))
        $line = $r.Line -match '^stopped: run after \d+s, \d+ of \d+ tests done; killed$'
        $sent = 'first ' + $c1.Line
        if ($c2) { $sent += ', second ' + $c2.Line }
        Verdict ($ended -and $line -and $r.Code -eq 4 -and $alive.Count -eq 0 -and $clean) (
            $sent + '; the run below uicheck when sent: ' + (Show-Procs $tree) + '; ' + (Show-Run $r) + '; alive after: ' + (Show-Procs $alive) +
            '; warm host tree left out: ' + (($hostIds.Keys | Sort-Object) -join ',') + '; newest run clean=' + $clean)
    } finally { Stop-Launch $dir; Remove-Parked 'SlowCheck.cs' }
}
function Item50 { Test-ConsoleStop '0' $true }
function Item51 { Test-ConsoleStop '1' $false }

# 52. Close the console window during a run -> the children die with the job; runs\<id> may stay until the next sweep
#     (inferred). (WindowsJob.cs:6-12, DotnetProcess.cs:114-116) The close comes as soon as dotnet, node and the
#     browser run (SlowCheck keeps them up); the warm host's tree is no child of the run (Get-RunTree).
function Item52 {
    $dir = $null
    Write-SlowCheck
    try {
        $started = Start-ConsoleRun @('dotnet', 'node', 'browser')
        $dir = $started[0]; $uicPid = $started[1]; $w = $started[2]; $tree = @($w.Tree)
        if (-not $w.Ready) {
            return Fail ('the run ended (or 600 s passed) before dotnet, node and the browser were seen at once: ' + (Show-Run (Get-LaunchResult $dir)) +
                '; last sample below it: ' + (Show-Procs $tree) + '; names seen in any sample: ' + $w.Names)
        }
        $c = Ctl @('close', [string](Get-LaunchPid $dir 'launcher.pid'))
        $gone = Wait-Until { @(Get-Alive $tree).Count -eq 0 -and $null -eq (Get-Process -Id $uicPid -ErrorAction SilentlyContinue) } 30 500
        $alive = @(Get-Alive $tree)
        Verdict $gone ('close: ' + $c.Line + '; the run below uicheck ' + $uicPid + ': ' + (Show-Procs $tree) + '; alive after 30 s: ' + (Show-Procs $alive))
    } finally { Stop-Launch $dir; Remove-Parked 'SlowCheck.cs' }
}
