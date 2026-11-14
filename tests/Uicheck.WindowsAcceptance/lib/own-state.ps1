# -Part own, the browsers, the state directory and the host (windows-run.md items 1-36). Each Item<n> returns an
# outcome; the expected lines are copied from windows-run.md and the code it cites; "(inferred)" marks what the
# checklist itself marks so.

# 1. `uicheck install-browsers 1>out.txt 2>err.txt` -> out.txt holds only `browsers installed: chromium`; the progress
#    is in err.txt. (Uicheck/InstallBrowsersCommand.cs:93,104-128) A fresh full PLAYWRIGHT_BROWSERS_PATH under -Work
#    makes the download (and so the progress) happen even when the browsers are installed already.
function Item1 {
    $dir = Join-Path $script:Work 'browsers1'
    try {
        $r = Uic @('install-browsers') @{ PLAYWRIGHT_BROWSERS_PATH = $dir } 1800
        [IO.File]::WriteAllText((Join-Path $script:Work 'item1-out.txt'), $r.Out, $script:Utf8)
        [IO.File]::WriteAllText((Join-Path $script:Work 'item1-err.txt'), $r.Err, $script:Utf8)
        $outLines = @(($r.Out -split "`r?`n") | Where-Object { $_.Length -gt 0 })
        $ok = $r.Code -eq 0 -and $outLines.Count -eq 1 -and $outLines[0] -eq 'browsers installed: chromium' -and $r.Err.Trim().Length -gt 0
        Verdict $ok ((Show-Run $r) + ' stdout lines=' + $outLines.Count + ' stderr bytes=' + $r.Err.Length)
    } finally { Remove-Tree $dir }
}

# 2. After it, %LOCALAPPDATA%\ms-playwright holds Chromium (inferred). (Uicheck.Core/Run/RunEnvironment.cs:252)
#    Here: install-browsers with no PLAYWRIGHT_BROWSERS_PATH, then a chromium-* folder with a chrome.exe in it.
function Item2 {
    $r = Uic @('install-browsers') @{} 1800
    $root = Join-Path $env:LOCALAPPDATA 'ms-playwright'
    $chromes = @()
    if (Test-Path -LiteralPath $root) {
        $chromes = @(Get-ChildItem -LiteralPath $root -Directory -Filter 'chromium-*' | ForEach-Object {
            Get-ChildItem -LiteralPath $_.FullName -Recurse -Filter 'chrome.exe' -ErrorAction SilentlyContinue })
    }
    Verdict ($r.Code -eq 0 -and $chromes.Count -gt 0) ((Show-Run $r) + ' chrome.exe under ' + $root + ': ' + (($chromes | ForEach-Object { $_.FullName }) -join ', '))
}

# 7. icacls %LOCALAPPDATA%\uicheck\<site> -> one entry, your user (OI)(CI)(F), nothing inherited (no (I)).
#    (Uicheck.Core/Host/StateDirectoryGuard.cs:127-173,199-215) Here the state root is UICHECK_STATE_DIR under -Work.
function Item7 {
    $d = Get-Dacl $script:LabState
    Verdict (Test-UserOnlyDir $d) (Show-Dacl $d)
}

# 8. icacls ...\<site>\storage-state.json -> only your user (F), nothing inherited; no storage-state.json.new-* left.
#    (Uicheck.Core/Sites/StorageState.cs:55-60,141-180)
function Item8 {
    $file = Join-Path $script:LabState 'storage-state.json'
    $d = Get-Dacl $file
    $one = $d.Protected -and @($d.Rules).Count -eq 1 -and $d.Rules[0].Sid -eq $script:UserSid -and -not $d.Rules[0].Inherited -and
        $d.Rules[0].Rights -eq [Security.AccessControl.FileSystemRights]::FullControl -and $d.Rules[0].Type -eq 'Allow'
    $left = @(Get-ChildItem -LiteralPath $script:LabState -Force -Filter 'storage-state.json.new-*')
    Verdict ($one -and $left.Count -eq 0) ((Show-Dacl $d) + ' new-* files=' + $left.Count)
}

# 9. uicheck login <site> --check -> `login ok: <site>`. (SiteLogin.cs:107)
function Item9 {
    $r = Uic @('login', 'lab', '--check') @{} 180
    Verdict ($r.Code -eq 0 -and $r.Line -eq 'login ok: lab') (Show-Run $r)
}

# 10. Add Everyone:Read to the site folder, then `uicheck --site <site> ping` -> works, and the folder's DACL is back
#     to your user only. (StateDirectoryGuard.cs:141-152) The reset is the guard's at the start of a host
#     (PrepareWindows), not on a command to a running host: the warm host is stopped first, so the ping starts a new
#     host, and the DACL is read once that host answered.
function Item10 {
    $old = Get-HostPid $script:LabState
    $s = Uic @('--site', 'lab', 'stop') @{} 60
    $stopped = $old -eq 0 -or (Wait-Until { $null -eq (Get-Process -Id $old -ErrorAction SilentlyContinue) } 30)
    $null = Icacls @($script:LabState, '/grant', ('*' + $script:EveryoneSid + ':(OI)(CI)(R)'))
    $before = Get-Dacl $script:LabState
    $planted = @($before.Rules | Where-Object { $_.Sid -eq $script:EveryoneSid }).Count -gt 0
    $r = Uic @('--site', 'lab', 'ping') @{} 120
    $newPid = Get-PingPid $r
    $after = Get-Dacl $script:LabState
    Verdict ($stopped -and $planted -and $null -ne $newPid -and $newPid -ne $old -and (Test-UserOnlyDir $after)) (
        'host ' + $old + ' stopped=' + $stopped + ' (' + (Show-Run $s) + '); Everyone planted=' + $planted + '; ' + (Show-Run $r) + '; after: ' + (Show-Dacl $after))
}

# 11. Replace the site folder with a junction (mklink /J ...\<site> C:\other), then ping -> `state directory is a
#     symbolic link: <path>` exit 3; C:\other's DACL unchanged. (StateDirectoryGuard.cs:131-134, StateDirectoryCheck.cs:68)
#     Here the site jx, whose state folder is the junction, and <scene>\other11 as C:\other.
function Item11 { Test-StateLink 'jx' '/J' 'other11' }

# 12. The same with mklink /D (admin or Developer Mode) -> the same line. Here the site jd.
function Item12 { Test-StateLink 'jd' '/D' 'other12' }

function Test-StateLink([string]$Site, [string]$Switch, [string]$OtherName) {
    $link = Join-Path $script:StateRoot $Site
    $other = New-Dir (Join-Path $script:Scene $OtherName)
    try {
        $sddl = Get-Sddl $other
        if (-not (New-Link $Switch $link $other)) { return Skip ('mklink ' + $Switch + ' failed: ' + $script:LastLinkOutput + ' (a directory symbolic link needs admin or Developer Mode)') }
        $r = Uic @('--site', $Site, 'ping') @{} 120
        $expected = 'state directory is a symbolic link: ' + $link
        $same = (Get-Sddl $other) -eq $sddl
        Verdict ($r.Code -eq 3 -and $r.Line -eq $expected -and $same) ((Show-Run $r) + '; target DACL unchanged=' + $same)
    } finally {
        $null = Uic @('--site', $Site, 'stop') @{} 60
        if (Test-Link $link) { [IO.Directory]::Delete($link, $false) }
        Remove-Tree $other
    }
}

# 23. Replace storage-state.json with a file symlink (mklink), then a command that uses the login -> `storage state is
#     not owner-only: <path>` (where it prints: inferred). (StorageState.cs:111-115, StorageStateUse.cs:48)
#     The command here: login --check (SiteLogin.cs:83-87 reads the state for use).
function Item23 {
    $file = Join-Path $script:LabState 'storage-state.json'
    $aside = $file + '.wa23'
    $copyDir = New-Dir (Join-Path $script:Scene 'other23')
    $moved = $false
    try {
        Copy-Item -LiteralPath $file -Destination (Join-Path $copyDir 'ss.json')
        Move-Item -LiteralPath $file -Destination $aside
        $moved = $true
        if (-not (New-Link '' $file (Join-Path $copyDir 'ss.json'))) { return Skip ('mklink (file) failed: ' + $script:LastLinkOutput + ' (a symbolic link needs admin or Developer Mode)') }
        $r = Uic @('login', 'lab', '--check') @{} 180
        Verdict ($r.Code -eq 3 -and $r.Line -eq ('storage state is not owner-only: ' + $file)) (Show-Run $r)
    } finally {
        if (Test-Link $file) { [IO.File]::Delete($file) }
        if ($moved) { Move-Item -LiteralPath $aside -Destination $file }
        Remove-Tree $copyDir
    }
}

# 73 (writable half). Replace storage-state.json with a file another account ... can write, then a command that uses
#     the login -> `storage state is not owner-only: <path>`. Here Everyone gets write on the file itself.
function Item73Writable {
    $file = Join-Path $script:LabState 'storage-state.json'
    $sddl = Get-Sddl $file
    try {
        $null = Icacls @($file, '/grant', ('*' + $script:EveryoneSid + ':(W)'))
        $r = Uic @('login', 'lab', '--check') @{} 180
        Verdict ($r.Code -eq 3 -and $r.Line -eq ('storage state is not owner-only: ' + $file)) (Show-Run $r)
    } finally { Set-Sddl $file $sddl }
}

# 25. uicheck --site demo ping -> `host pid=<n> up=<s>s sessions=<k>`; no console window appears for the host.
#     (Uicheck.Core/Host/PingCommand.cs:22, Uicheck/HostClient.cs:359-377) The window: the console of the host process
#     has no window, or one that is not visible (GetConsoleWindow after AttachConsole).
function Item25 {
    $null = Uic @('--site', 'lab', 'stop') @{} 60
    $r = Uic @('--site', 'lab', 'ping') @{} 120
    $hostPid = Get-PingPid $r
    if ($null -eq $hostPid) { return Fail (Show-Run $r) }
    $w = Ctl @('window', [string]$hostPid)
    $noWindow = $w.Line -match '^hwnd=0x0 ' -or $w.Line -match ' visible=0$'
    Verdict $noWindow ((Show-Run $r) + '; console of the host: ' + $w.Line)
}

# 29. ...\<site>\host.log -> `<utc> host note: the host stays in the session of the terminal`.
#     (Uicheck/Program.cs:490-496,540-545,613-615; the time is yyyy-MM-ddTHH:mm:ss.fffZ, Program.cs:626) The host
#     holds host.log open: it is read with FileShare.ReadWrite (Read-SharedLines).
function Item29 {
    $log = Join-Path $script:LabState 'host.log'
    if (-not (Test-Path -LiteralPath $log)) { return Fail ('no ' + $log) }
    $lines = @(Read-SharedLines $log)
    $hit = @($lines | Where-Object { $_ -match '^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z host note: the host stays in the session of the terminal$' })
    Verdict ($hit.Count -gt 0) ('matching lines=' + $hit.Count + ' of ' + $lines.Count + '; last: ' + ($lines | Select-Object -Last 1))
}

# 26. [IO.Directory]::GetFiles('\\.\pipe\') | sls uicheck- -> one pipe uicheck-<16 hex> per state folder.
#     (HostPaths.cs:37,61,149-153) Two warm hosts (lab, p26): both computed names are there, distinct, and every
#     uicheck- pipe has the form.
function Item26 {
    $a = Get-PingPid (Uic @('--site', 'lab', 'ping') @{} 120)
    $b = Get-PingPid (Uic @('--site', 'p26', 'ping') @{} 120)
    try {
        $pipes = Get-UicheckPipes
        $lab = Get-PipeName $script:LabState
        $p26 = Get-PipeName (Join-Path $script:StateRoot 'p26')
        $formed = @($pipes | Where-Object { $_ -notmatch '^uicheck-[0-9a-f]{16}$' }).Count -eq 0
        $ok = $null -ne $a -and $null -ne $b -and $a -ne $b -and ($pipes -contains $lab) -and ($pipes -contains $p26) -and $lab -ne $p26 -and $formed
        Verdict $ok ('hosts ' + $a + ',' + $b + '; expected ' + $lab + ',' + $p26 + '; pipes: ' + ($pipes -join ','))
    } finally { $null = Uic @('--site', 'p26', 'stop') @{} 60 }
}

# 27. The same UICHECK_STATE_DIR spelled in another case (C:\USERS\...); ping -> the same pid and pipe. (HostPaths.cs:59-61)
function Item27 {
    $a = Get-PingPid (Uic @('--site', 'lab', 'ping') @{} 120)
    $r = Uic @('--site', 'lab', 'ping') @{ UICHECK_STATE_DIR = $script:StateRoot.ToUpperInvariant() } 120
    $b = Get-PingPid $r
    $pipe = Get-PipeName $script:LabState
    $ok = $null -ne $a -and $a -eq $b -and (Get-UicheckPipes) -contains $pipe -and (Get-PipeName ($script:LabState.ToUpperInvariant())) -eq $pipe
    Verdict $ok ('pid ' + $a + ' then ' + $b + ' (' + (Show-Run $r) + '); pipe ' + $pipe)
}

# 28. A state path longer than 107 bytes -> no `path too long for the host socket` refusal (Unix only).
#     (HostPaths.cs:158-159)
function Item28 {
    $root = Join-Path $script:Scene ('long-' + ('x' * 110))
    try {
        $r = Uic @('--site', 'lab', 'ping') @{ UICHECK_STATE_DIR = $root } 120
        $len = [Text.Encoding]::UTF8.GetByteCount((Join-Path $root 'lab\host.sock'))
        Verdict ($null -ne (Get-PingPid $r) -and ($r.Out + $r.Err) -notmatch 'path too long') ('socket path bytes=' + $len + '; ' + (Show-Run $r))
    } finally {
        $null = Uic @('--site', 'lab', 'stop') @{ UICHECK_STATE_DIR = $root } 60
        Remove-Tree $root
    }
}

# 34. Kill the host (Task Manager; here taskkill /F); ping -> a new pid. (HostClient.cs:251-260)
function Item34 {
    $a = Get-PingPid (Uic @('--site', 'lab', 'ping') @{} 120)
    if ($null -eq $a) { return Fail 'no warm host' }
    $k = Invoke-Exe 'taskkill.exe' @('/F', '/PID', [string]$a) @{} 30
    $gone = Wait-Until { $null -eq (Get-Process -Id $a -ErrorAction SilentlyContinue) } 20
    $r = Uic @('--site', 'lab', 'ping') @{} 120
    $b = Get-PingPid $r
    Verdict ($gone -and $null -ne $b -and $b -ne $a) ('killed ' + $a + ' (' + $k.Line + '); ' + (Show-Run $r))
}

# 36. ...\<site>\journal\default.jsonl -> one JSON line per command; its ACL is the folder's, user-only (inferred).
#     (Uicheck.Core/Host/HostJournal.cs:114,137-141) Here the session j36 (two commands) so the count is exact.
function Item36 {
    $journal = Join-Path $script:LabState 'journal\j36.jsonl'
    $r1 = Uic @('--site', 'lab', '--session', 'j36', 'open', 'SO301000') @{} 180
    $r2 = Uic @('--site', 'lab', '--session', 'j36', 'get', 'Order.Description') @{} 180
    if (-not (Test-Path -LiteralPath $journal)) { return Fail ('no ' + $journal + '; ' + (Show-Run $r1) + '; ' + (Show-Run $r2)) }
    $lines = @(Read-SharedLines $journal)
    $json = 0
    foreach ($l in $lines) { try { $null = $l | ConvertFrom-Json; $json++ } catch { } }
    $d = Get-Dacl $journal
    Verdict ($lines.Count -eq 2 -and $json -eq 2 -and (Test-InheritedUserOnly $d)) ('lines=' + $lines.Count + ' json=' + $json + '; ' + (Show-Dacl $d))
}

# 66. uicheck shot <addr> -> `<path> <w>x<h> tokens=<n>`; the PNG's ACL is the state folder's (inferred).
#     (Uicheck.Core/Browser/ShotCommand.cs:85-88,106-110) In the session j36, after its open.
function Item66 {
    $r = Uic @('--site', 'lab', '--session', 'j36', 'shot', 'Order.OrderNbr') @{} 180
    if ($r.Code -ne 0 -or $r.Line -notmatch '^(.+\.png) (\d+)x(\d+) tokens=(\d+)$') { return Fail (Show-Run $r) }
    $png = $Matches[1]
    if (-not (Test-Path -LiteralPath $png)) { return Fail ((Show-Run $r) + '; no such file') }
    $d = Get-Dacl $png
    Verdict (Test-InheritedUserOnly $d) ((Show-Run $r) + '; ' + (Show-Dacl $d))
}
