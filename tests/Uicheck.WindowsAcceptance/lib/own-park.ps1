# -Part own, park, run and skill (windows-run.md items 37-73). The lines are copied from windows-run.md and the code:
# parkDir refusals are `parkDir refused: <reason>: <path>` exit 2 (Uicheck.Core/Park/ParkCommand.cs:77, the reasons
# ParkDirGuard.cs:24-39); run refusals `test project refused: <reason>` (RunAnswer.cs:145, ProjectReason.cs).

function Park-Lab([string]$Name, [string]$ParkDir, [string[]]$More = @()) {
    Write-Sites $ParkDir
    try { Uic (@('--site', 'lab', 'park', 'seven', '--name', $Name) + $More) @{} 180 } finally { Write-Sites }
}

# 37. park default --name SaveCheck -> `parked <path> steps=<n> asserts=<k>`; the file is in <parkDir>\parked\pending\,
#     with parkDir's inherited ACL. (Uicheck.Core/Park/ParkCommand.cs:111, ParkFile.cs:28) The journal here is the
#     session "seven". The file inherits from the folder it is made in, parked\pending, which uicheck makes for the
#     user alone and protected: stricter than "parkDir's". So the expectation: pending holds the user-only DACL (as
#     the state folder, Test-UserOnlyDir), and every rule of the file is inherited, none explicit, all the user's, the
#     SIDs and rights those pending passes on to files.
function Item37 {
    $r = Uic @('--site', 'lab', 'park', 'seven', '--name', 'LabCheck', '--assert-shot', '7') @{} 180
    $pending = Join-Path $script:Park 'parked\pending'
    $file = Join-Path $pending 'LabCheck.cs'
    if ($r.Code -ne 0 -or $r.Line -notmatch '^parked (.+) steps=\d+ asserts=\d+' -or -not (Test-Path -LiteralPath $file)) { return Fail ((Show-Run $r) + '; file there=' + (Test-Path -LiteralPath $file)) }
    $fd = Get-Dacl $file
    $pd = Get-Dacl $pending
    $passed = @($pd.Rules | Where-Object { ($_.Inheritance -band [Security.AccessControl.InheritanceFlags]::ObjectInherit) -ne 0 } |
        ForEach-Object { $sid = $_.Sid; if ($sid -eq 'S-1-3-0') { $sid = $fd.Owner }; $sid + ':' + $_.Type + ':' + [int]$_.Rights } | Sort-Object -Unique)
    $has = @($fd.Rules | ForEach-Object { $_.Sid + ':' + $_.Type + ':' + [int]$_.Rights } | Sort-Object -Unique)
    $pendingUserOnly = Test-UserOnlyDir $pd
    $same = ($passed -join ';') -eq ($has -join ';')
    Verdict ($pendingUserOnly -and (Test-InheritedUserOnly $fd) -and $same) (
        (Show-Run $r) + '; file: ' + (Show-Dacl $fd) + '; pending user-only=' + $pendingUserOnly + ': ' + (Show-Dacl $pd) + '; parkDir: ' + (Show-Dacl (Get-Dacl $script:Park)))
}

# 39. park <full path in another case>\JOURNAL\default.jsonl --name X -> accepted. (Uicheck/ParkCommand.cs:135-145)
function Item39 {
    $journal = (Join-Path $script:LabState 'JOURNAL\SEVEN.JSONL').ToUpperInvariant()
    try {
        $r = Uic @('--site', 'lab', 'park', $journal, '--name', 'CaseCheck') @{} 180
        Verdict ($r.Code -eq 0 -and $r.Line -match '^parked .+ steps=\d+ asserts=\d+') ($journal + ': ' + (Show-Run $r))
    } finally {
        foreach ($f in @(Get-ChildItem -LiteralPath (Join-Path $script:Park 'parked\pending') -Filter 'CaseCheck*')) { Remove-Item -LiteralPath $f.FullName -Force }
    }
}

# 42. parkDir a junction or symlink, or under one -> `parkDir refused: is a symbolic link: <path>`.
#     (ParkFile.cs:56-73, ParkDirGuard.cs:220) The junction itself and a folder under a junction; a directory symbolic
#     link too where mklink /D may be made (else it is named as not tried).
function Item42 {
    $real = New-Dir (Join-Path $script:Scene 'p42real')
    $upReal = New-Dir (Join-Path $script:Scene 'p42upreal')
    [void](New-Dir (Join-Path $upReal 'x'))
    $j = Join-Path $script:Scene 'p42j'; $up = Join-Path $script:Scene 'p42up'; $d = Join-Path $script:Scene 'p42d'
    try {
        $seen = @(); $ok = $true
        $cases = @()
        if (New-Link '/J' $j $real) { $cases += , @('junction', $j) } else { $ok = $false; $seen += 'junction not made: ' + $script:LastLinkOutput }
        if (New-Link '/J' $up $upReal) { $cases += , @('under a junction', (Join-Path $up 'x')) } else { $ok = $false; $seen += 'junction not made' }
        if (New-Link '/D' $d $real) { $cases += , @('symlink', $d) } else { $seen += 'symlink: not tried (mklink /D: ' + $script:LastLinkOutput + ')' }
        foreach ($c in $cases) {
            $r = Park-Lab 'LinkCheck' $c[1]
            $hit = $r.Code -eq 2 -and $r.Line -match '^parkDir refused: is a symbolic link: '
            if (-not $hit) { $ok = $false }
            $seen += $c[0] + ': ' + (Show-Run $r)
        }
        Verdict $ok ($seen -join '; ')
    } finally {
        foreach ($l in @($j, $up, $d)) { if (Test-Link $l) { [IO.Directory]::Delete($l, $false) } }
        Remove-Tree $real; Remove-Tree $upReal
    }
}

# 43. parked a junction -> `parkDir refused: parked is a symbolic link: <path>`. (ParkDirGuard.cs:19)
function Item43 {
    $park = New-Dir (Join-Path $script:Scene 'p43')
    $target = New-Dir (Join-Path $script:Scene 'p43target')
    $link = Join-Path $park 'parked'
    try {
        if (-not (New-Link '/J' $link $target)) { return Fail ('junction not made: ' + $script:LastLinkOutput) }
        $r = Park-Lab 'LinkCheck' $park
        Verdict ($r.Code -eq 2 -and $r.Line -match '^parkDir refused: parked is a symbolic link: ') (Show-Run $r)
    } finally {
        if (Test-Link $link) { [IO.Directory]::Delete($link, $false) }
        Remove-Tree $park; Remove-Tree $target
    }
}

# 44. parkDir = the state folder in another case -> `parkDir refused: overlaps the state directory: <path>`.
#     (ParkDirGuard.cs:18,433-450)
function Item44 {
    $r = Park-Lab 'OverlapCheck' ($script:LabState.ToUpperInvariant())
    Verdict ($r.Code -eq 2 -and $r.Line -match '^parkDir refused: overlaps the state directory: ') (Show-Run $r)
}

# 45 (writable half). parkDir ... writable by Everyone -> refused (`parkDir refused: ...`, the same lines as on Linux:
#     `is writable by others`, ParkDirGuard.cs:35). (Uicheck.Core/Park/ParkDirGuard.cs, Uicheck.Core/Sites/WindowsDacl.cs)
function Item45Writable {
    $park = New-Dir (Join-Path $script:Scene 'p45')
    try {
        $null = Icacls @($park, '/grant', ('*' + $script:EveryoneSid + ':(OI)(CI)(W)'))
        $r = Park-Lab 'WritableCheck' $park
        Verdict ($r.Code -eq 2 -and $r.Line -eq ('parkDir refused: is writable by others: ' + $park)) (Show-Run $r)
    } finally { Remove-Tree $park }
}

# 70. Give Everyone Modify on the parkDir, then park -> refused (`parkDir refused: ...`); remove it -> works.
function Item70 {
    $park = New-Dir (Join-Path $script:Scene 'p70')
    try {
        $null = Icacls @($park, '/grant', ('*' + $script:EveryoneSid + ':(OI)(CI)(M)'))
        $r1 = Park-Lab 'ModifyCheck' $park
        $null = Icacls @($park, '/remove:g', ('*' + $script:EveryoneSid))
        $r2 = Park-Lab 'ModifyCheck' $park
        Verdict ($r1.Code -eq 2 -and $r1.Line -match '^parkDir refused: ' -and $r2.Code -eq 0 -and $r2.Line -match '^parked ') ('with Modify: ' + (Show-Run $r1) + '; removed: ' + (Show-Run $r2))
    } finally { Remove-Tree $park }
}

# ---- run ------------------------------------------------------------------------------------------------------------

$script:RunsStarted = 0

function Write-Parked([string]$Name, [string]$Text) { [IO.File]::WriteAllText((Join-Path $script:Park ('parked\' + $Name)), $Text, $script:Utf8) }
function Remove-Parked([string]$Name) { $f = Join-Path $script:Park ('parked\' + $Name); if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }

# The probe of item 57: a test of category SO301000 that writes its environment to a file of -Work.
function Get-EnvProbe([string]$OutFile) {
    $path = $OutFile.Replace('"', '""')
    "using NUnit.Framework;`n`nnamespace Parked;`n`n[TestFixture]`n[Category(`"SO301000`")]`npublic sealed class EnvProbe`n{`n" +
    "    [Test]`n    public async Task EnvProbeAsync()`n    {`n" +
    "        string[] names = [`"USERPROFILE`", `"HOME`", `"DOTNET_CLI_HOME`", `"TEMP`", `"TMP`", `"SystemRoot`", `"windir`", `"ProgramFiles`"];`n" +
    "        await File.WriteAllLinesAsync(@`"$path`", names.Select(name => name + `"=`" + (Environment.GetEnvironmentVariable(name) ?? `"<unset>`")));`n" +
    "    }`n}`n"
}

# 47 + 48 + 57 in one run (LabCheck and the probe of 57):
# 47. uicheck --site <s> run --all -> `<n> tests: <p> passed <f> failed <s> skipped screens=<k> fresh=... <t>s: ...`;
#     needs dotnet.exe on PATH or DOTNET_HOST_PATH. (RunAnswer.cs:295-360, DotnetLocator.cs:42-61) Exit 0 (all passed).
# 48. During a run -> dotnet, testhost, node and chrome in one job. (Uicheck/WindowsJob.cs:25-60, DotnetProcess.cs:110-120)
#     Here: the job handles uicheck.exe holds (DuplicateHandle + JobObjectBasicProcessIdList) hold every dotnet,
#     test process, node and browser below it, seen in one sample (Watch-RunTree, every 1 s) with all four roles
#     (Get-Role: the tests run in a dotnet.exe matched by its command line, testhost.dll / Parked.dll; the browser
#     chrome-headless-shell.exe). The warm host the run starts (a uicheck.exe below it, with its own node and browser)
#     is no part of the run: its tree is pruned (Get-RunTree).
# 57. A test that prints its environment -> USERPROFILE, HOME, DOTNET_CLI_HOME are the run's private home; TEMP/TMP the
#     run's tmp; SystemRoot, windir, ProgramFiles kept. (RunEnvironment.cs:62-80,163-215; home and tmp are
#     <state>\runs\<id>\home and \tmp, RunEnvironment.cs:37,47)
function Items47-48-57 {
    $envFile = Join-Path $script:Work 'item57-env.txt'
    if (Test-Path -LiteralPath $envFile) { Remove-Item -LiteralPath $envFile -Force }
    Write-Parked 'EnvProbe.cs' (Get-EnvProbe $envFile)
    # SlowCheck keeps the test exe, node and the browser up long enough for the sampling of 48.
    Write-SlowCheck
    try {
        $script:RunsStarted++
        $h = Start-Uic @('--site', 'lab', 'run', '--all', '--timeout-seconds', '900')
        $uicPid = $h.Process.Id
        $job = $null; $sample = @(); $roles = @('dotnet', 'test', 'node', 'browser')
        $w = Watch-RunTree $uicPid $roles ({ $h.Process.HasExited }.GetNewClosure()) 900
        if ($w.Ready) {
            $job = Ctl @('job', [string]$uicPid)
            $sample = @($roles | ForEach-Object { Get-Role $w.Tree $_ })
        }
        $r = Wait-Exe $h 900
        $o47 = Verdict ($r.Code -eq 0 -and $r.Line -match $script:RunLine) (Show-Run $r)
        $seenNames = $w.Names
        if ($null -eq $job) {
            $o48 = Fail ('never saw dotnet, the test process, node and the browser at once below uicheck (warm host pruned); missing in the last sample: ' +
                (@(Get-MissingRoles $w.Tree $roles) -join ',') + '; names seen below uicheck: ' + $seenNames + '; dotnet seen: ' + (Show-DotnetCommands $w.Seen))
        } else {
            $inJob = @{}
            foreach ($l in @($job.Out -split "`r?`n")) { if ($l -match 'pids=([\d,]+)') { foreach ($x in $Matches[1].Split(',')) { $inJob[[int]$x] = $true } } }
            $outside = @($sample | Where-Object { $null -ne $_ -and $null -ne $_.Id -and -not $inJob.ContainsKey($_.Id) })
            $o48 = Verdict ($job.Code -eq 0 -and $inJob.Count -gt 0 -and $outside.Count -eq 0) (
                'sampled ' + (Show-Procs $sample) + '; job helper exit=' + $job.Code + ': ' + (($job.Out.Trim()) -replace '\s+', ' ') + '; outside the job: ' + (Show-Procs $outside) +
                '; names seen below uicheck: ' + $seenNames)
        }
        Write-Result '47' $o47.Status $o47.Seen
        Write-Result '48' $o48.Status $o48.Seen
        if (-not (Test-Path -LiteralPath $envFile)) { Write-Result '57' 'FAIL' ('the probe wrote no ' + $envFile + '; ' + (Show-Run $r)); return }
        $vars = @{}
        foreach ($l in [IO.File]::ReadAllLines($envFile)) { $i = $l.IndexOf('='); if ($i -gt 0) { $vars[$l.Substring(0, $i)] = $l.Substring($i + 1) } }
        $runs = [regex]::Escape((Join-Path $script:LabState 'runs'))
        $runHome = $vars['USERPROFILE']
        $homeOk = $runHome -match ('^' + $runs + '\\[^\\]+\\home$') -and $vars['HOME'] -eq $runHome -and $vars['DOTNET_CLI_HOME'] -eq $runHome
        $runDir = Split-Path -Parent $runHome
        $tmpOk = $vars['TEMP'] -eq (Join-Path $runDir 'tmp') -and $vars['TMP'] -eq (Join-Path $runDir 'tmp')
        $kept = $vars['SystemRoot'] -eq $env:SystemRoot -and $vars['windir'] -eq $env:windir -and $vars['ProgramFiles'] -eq $env:ProgramFiles
        $o57 = Verdict ($homeOk -and $tmpOk -and $kept) ((($vars.Keys | Sort-Object | ForEach-Object { $_ + '=' + $vars[$_] }) -join '; '))
        Write-Result '57' $o57.Status $o57.Seen
    } finally {
        Remove-Parked 'EnvProbe.cs'
        Remove-Parked 'SlowCheck.cs'
        if (Test-Path -LiteralPath $envFile) { Remove-Item -LiteralPath $envFile -Force }
    }
}

# 55. In the parkDir's nuget.config, a source C:\feed -> `test project refused: nuget.config: source not relative`
#     exit 2; \\server\share -> `... source not allowed`; ..\x -> `... source outside parkDir`; the local feed in another
#     case -> accepted. (Uicheck.Core/Run/NuGetConfigAllowList.cs:306-375, ProjectReason.cs:59-61) "accepted": the run
#     goes on to its tests (the result line).
function Item55 {
    $config = Join-Path $script:Park 'nuget.config'
    $bytes = [IO.File]::ReadAllBytes($config)
    $text = [IO.File]::ReadAllText($config)
    $cases = @(
        @('C:\feed', '^test project refused: nuget\.config: source not relative$', 2),
        @('\\server\share', '^test project refused: nuget\.config: source not allowed$', 2),
        @('..\x', '^test project refused: nuget\.config: source outside parkDir$', 2),
        @('PACKAGES', $script:RunLine, 0))
    $ok = $true; $seen = @()
    try {
        foreach ($c in $cases) {
            [IO.File]::WriteAllText($config, $text.Replace('value="packages"', 'value="' + $c[0] + '"'), $script:Utf8)
            $r = Invoke-Run
            $hit = $r.Code -eq $c[2] -and $r.Line -match $c[1]
            if (-not $hit) { $ok = $false }
            $seen += $c[0] + ': ' + (Show-Run $r)
        }
    } finally { [IO.File]::WriteAllBytes($config, $bytes) }
    Verdict $ok ($seen -join '; ')
}

# 56. A syntax error in an accepted parked\X.cs -> `build failed: 1 error, first parked/X.cs(<l>,<c>) CS<code>; log
#     <path>` exit 3. (Uicheck.Core/Run/BuildErrors.cs:136-146, RunAnswer.cs:187-197) The count is what the build
#     reports (a planted error may give more than one, and MSBuild may repeat one): `build failed: <n> error(s), first
#     ...` with n >= 1. The plant: `int x = 1` without its ';' on line 8, so the first error is CS1002 at (8,18), the
#     place right after the `1`; the place and the code are asserted.
function Item56 {
    Write-Parked 'Syntax.cs' "namespace Parked;`n`n[NUnit.Framework.Category(`"SO301000`")]`npublic static class Syntax`n{`n    public static void Run()`n    {`n        int x = 1`n    }`n}`n"
    try {
        $r = Invoke-Run
        $m = [regex]::Match($r.Line, '^build failed: (\d+) errors?, first parked/Syntax\.cs\((\d+),(\d+)\) (CS\d{4}); log .+')
        $ok = $r.Code -eq 3 -and $m.Success -and [int]$m.Groups[1].Value -ge 1 -and $m.Groups[2].Value -eq '8' -and $m.Groups[3].Value -eq '18' -and $m.Groups[4].Value -eq 'CS1002'
        Verdict $ok ((Show-Run $r) + '; expected the first error parked/Syntax.cs(8,18) CS1002')
    } finally { Remove-Parked 'Syntax.cs' }
}

# 67. A parked test that fails during run -> `FAIL ... trace=<state>\runs\<id>\traces\<Name>.<Name>Async.zip`.
#     (Uicheck.Testing/ParkedTrace.cs:196-237,324-363) The failure: the lab's save answers 500 (POST /__break-save of
#     FixtureServer), so the net step of LabCheck fails.
function Item67 {
    try {
        $null = Invoke-WebRequest -UseBasicParsing -Method Post -Uri ($script:Origin + '/__break-save')
        $r = Invoke-Run
        $pattern = 'FAIL SO301000 LabCheck .* trace=(' + [regex]::Escape((Join-Path $script:LabState 'runs')) + '\\[^\\]+\\traces\\LabCheck\.LabCheckAsync\.zip)'
        $m = [regex]::Match($r.Line, $pattern, 'IgnoreCase')
        $there = $m.Success -and (Test-Path -LiteralPath $m.Groups[1].Value)
        Verdict ($r.Code -eq 1 -and $m.Success -and $there) ((Show-Run $r) + '; trace file there=' + $there)
    } finally { $null = Invoke-WebRequest -UseBasicParsing -Method Post -Uri ($script:Origin + '/__reset') }
}

# 68. UICHECK_TRACE_DIR outside <state>\runs\<id>\traces (a test run outside run) -> the test fails with `trace dir
#     refused`. (ParkedTrace.cs:34,170-173) A copy of the park project outside the parkDir, `dotnet test` in it.
function Item68 {
    $copy = New-Dir (Join-Path $script:Scene 't68')
    $traces = New-Dir (Join-Path $script:Scene 't68traces')
    try {
        foreach ($n in @('Parked.csproj', 'Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props', 'nuget.config', 'packages.lock.json')) {
            Copy-Item -LiteralPath (Join-Path $script:Park $n) -Destination $copy
        }
        Copy-Item -LiteralPath (Join-Path $script:Park 'packages') -Destination $copy -Recurse
        [void](New-Dir (Join-Path $copy 'parked'))
        foreach ($f in @(Get-ChildItem -LiteralPath (Join-Path $script:Park 'parked') -File)) { Copy-Item -LiteralPath $f.FullName -Destination (Join-Path $copy 'parked') }
        $e = Merge-Env $script:DotnetEnv @{
            UICHECK_CONFIG_DIR = $script:Config; UICHECK_STATE_DIR = $script:StateRoot; UICHECK_SITE = 'lab'
            UICHECK_TRACE_DIR = $traces; NUGET_PACKAGES = (Join-Path $script:LabState 'packages')
        }
        $r = Invoke-Exe $script:Dotnet @('test', 'Parked.csproj', '-m:1', '--logger', 'console;verbosity=normal') $e 900 $copy
        $all = $r.Out + $r.Err
        Verdict ($r.Code -ne 0 -and $all.Contains('trace dir refused')) ('exit=' + $r.Code + ' "trace dir refused" in the output=' + $all.Contains('trace dir refused'))
    } finally { Remove-Tree $copy; Remove-Tree $traces }
}

# 72 (writable half). Give Everyone write on one file of the park project (parked\X.cs), then run -> `test project
#     refused: ... writable` (the line as on Linux: `parked file: writable by others`, ProjectReason.cs:23,114,
#     ParkProjectGuard.cs:312,387-390).
function Item72Writable {
    $file = Join-Path $script:Park 'parked\LabCheck.cs'
    $sddl = Get-Sddl $file
    try {
        $null = Icacls @($file, '/grant', ('*' + $script:EveryoneSid + ':(W)'))
        $r = Invoke-Run
        Verdict ($r.Line -eq 'test project refused: parked file: writable by others') (Show-Run $r)
    } finally { Set-Sddl $file $sddl }
}

# 49. During a run, end only uicheck.exe (Task Manager; here taskkill /F) -> testhost, node and chrome vanish at once;
#     a new run is not `busy: an earlier run's tests are still running ...`. (WindowsJob.cs:6-19, RunLock.cs:197)
#     "At once": every process of the run below uicheck is gone within 5 s of the kill. The run's tree is taken
#     without the warm host (Get-RunTree), which outlives a run by design; SlowCheck keeps the tests up. The whole tree
#     is sampled every 1 s (Watch-RunTree), and the kill comes as soon as dotnet, node and the browser are there.
function Item49 {
    Write-SlowCheck
    $h = $null
    try {
        $script:RunsStarted++
        $h = Start-Uic @('--site', 'lab', 'run', '--all', '--timeout-seconds', '900')
        $uicPid = $h.Process.Id
        $w = Watch-RunTree $uicPid @('dotnet', 'node', 'browser') ({ $h.Process.HasExited }.GetNewClosure()) 600
        $tree = @($w.Tree)
        if (-not $w.Ready) {
            $r0 = Wait-Exe $h 60
            return Fail ('the run ended (or 600 s passed) before dotnet, node and the browser were seen at once: ' + (Show-Run $r0) + '; last sample below it: ' +
                (Show-Procs $tree) + '; names seen in any sample: ' + $w.Names)
        }
        $k = Invoke-Exe 'taskkill.exe' @('/F', '/PID', [string]$uicPid) @{} 30
        $gone = Wait-Until { @(Get-Alive $tree).Count -eq 0 } 5 250
        $left = @(Get-Alive $tree)
        $null = Wait-Exe $h 30
        $h = $null
        if ($left.Count -gt 0) { foreach ($p in $left) { $null = Invoke-Exe 'taskkill.exe' @('/F', '/PID', [string]$p.Id) @{} 30 } }
        Remove-Parked 'SlowCheck.cs'
        $r = Invoke-Run
        Verdict ($gone -and $r.Line -notmatch '^busy:') ('killed uicheck ' + $uicPid + ' (' + $k.Line + '); the run below it: ' + (Show-Procs $tree) + '; left after 5 s: ' + (Show-Procs $left) + '; next run: ' + (Show-Run $r))
    } finally {
        if ($h -and -not $h.Process.HasExited) { $null = Invoke-Exe 'taskkill.exe' @('/F', '/T', '/PID', [string]$h.Process.Id) @{} 30 }
        Remove-Parked 'SlowCheck.cs'
    }
}

# 58. After the run, ...\<s>\runs\<id>\ holds no copy and no home; at most 5 runs kept.
#     (Uicheck.Core/Run/RunDirectory.cs:343-348, ParkProjectCopy.cs:339-342; the copy is runs\<id>\build,
#     RunExecution.cs:41) Runs until at least 6 have been started, then one more that must end with its result.
function Item58 {
    while ($script:RunsStarted -lt 6) { $null = Invoke-Run }
    $r = Invoke-Run
    $dirs = @(Get-RunDirs)
    if ($dirs.Count -eq 0) { return Fail ('no run directory; ' + (Show-Run $r)) }
    $newest = $dirs[-1].FullName
    $copy = Test-Path -LiteralPath (Join-Path $newest 'build')
    $homeThere = Test-Path -LiteralPath (Join-Path $newest 'home')
    Verdict ($r.Line -match $script:RunLine -and -not $copy -and -not $homeThere -and $dirs.Count -le 5) (
        'runs started=' + $script:RunsStarted + ' kept=' + $dirs.Count + ' newest=' + $newest + ' build=' + $copy + ' home=' + $homeThere + '; ' + (Show-Run $r))
}

# ---- skill install (CLAUDE_CONFIG_DIR under -Work, so nothing lands in the profile) --------------------------------

# 64. The target a symlink, no --force -> `skill not ours: <path> (use --force)`. (SkillInstall.cs:181-185) Exit 2.
function Item64 {
    $claude = Join-Path $script:Scene 'claude'
    $target = Join-Path $claude 'skills\uicheck\SKILL.md'
    $real = Join-Path $script:Scene 'skill64.md'
    try {
        [void](New-Dir (Split-Path -Parent $target))
        [IO.File]::WriteAllText($real, "name: uicheck`n", $script:Utf8)
        if (-not (New-Link '' $target $real)) { return Skip ('mklink (file) failed: ' + $script:LastLinkOutput + ' (needs admin or Developer Mode)') }
        $r = Uic @('skill', 'install', '--claude') @{ CLAUDE_CONFIG_DIR = $claude } 60
        Verdict ($r.Code -eq 2 -and $r.Line -eq ('skill not ours: ' + $target + ' (use --force)')) (Show-Run $r)
    } finally { Remove-Tree $claude; Remove-Tree $real }
}

# 65. The target read-only, then --force -> (inferred) `skill install failed: <path>` exit 3. (SkillInstall.cs:194-197)
function Item65 {
    $claude = Join-Path $script:Scene 'claude'
    $target = Join-Path $claude 'skills\uicheck\SKILL.md'
    try {
        [void](New-Dir (Split-Path -Parent $target))
        [IO.File]::WriteAllText($target, "x`n", $script:Utf8)
        Set-ItemProperty -LiteralPath $target -Name IsReadOnly -Value $true
        $r = Uic @('skill', 'install', '--claude', '--force') @{ CLAUDE_CONFIG_DIR = $claude } 60
        Verdict ($r.Code -eq 3 -and $r.Line -eq ('skill install failed: ' + $target)) (Show-Run $r)
    } finally { Remove-Tree $claude }
}
