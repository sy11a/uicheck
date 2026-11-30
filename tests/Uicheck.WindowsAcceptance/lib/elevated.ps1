# -Part elevated: the setup runs elevated; uicheck runs as the non-elevated user (UicUser: a /RL LIMITED /IT task)
# where the item says so. Every planted owner, ACL, account and disk is undone in a finally.

# Takes a tree back (owner Administrators, full control for Administrators) and deletes it; elevated only.
function Remove-Hard([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $null = Invoke-Exe 'icacls.exe' @($Path, '/setowner', ('*' + $script:AdminsSid), '/t', '/c', '/q') @{} 300
    $null = Invoke-Exe 'icacls.exe' @($Path, '/grant', ('*' + $script:AdminsSid + ':(OI)(CI)(F)'), '/t', '/c', '/q') @{} 300
    Remove-Tree $Path
}

function Set-OwnerAdmins([string]$Path) { $null = Icacls @($Path, '/setowner', ('*' + $script:AdminsSid)) }
function Set-OwnerUser([string]$Path) { $null = Icacls @($Path, '/setowner', ('*' + $script:UserSid)) }

# 15. In an elevated prompt, uicheck --site <site> ping -> `refusing to run as root or elevated: <path>`, and nothing is
#     created. (Uicheck.Core/Host/StateDirectoryGuard.cs, PrepareWindows; StateDirectoryCheck.cs:71) Run elevated here.
function Item15 {
    $root = Join-Path $script:Work 'e15root'
    try {
        $r = Uic @('--site', 'e15', 'ping') @{ UICHECK_STATE_DIR = $root } 120
        $made = Test-Path -LiteralPath (Join-Path $root 'e15')
        Verdict ($r.Line -eq ('refusing to run as root or elevated: ' + (Join-Path $root 'e15')) -and -not $made) ((Show-Run $r) + '; state folder made=' + $made + ' root made=' + (Test-Path -LiteralPath $root))
    } finally { Remove-Hard $root }
}

# 13. As admin, make a folder owned by another user whose DACL your user cannot change; point UICHECK_STATE_DIR at its
#     parent; ping -> `state directory is not owner-only: <path>` exit 3. (StateDirectoryGuard.cs:144-152) The other:
#     Administrators (deny-only in the user's filtered token); the user may only read and list.
function Item13 {
    $root = New-Dir (Join-Path $script:Work 'e13root')
    $dir = New-Dir (Join-Path $root 'e13')
    try {
        $null = Icacls @($dir, '/inheritance:r', '/grant:r', ('*' + $script:SystemSid + ':(OI)(CI)(F)'), ('*' + $script:AdminsSid + ':(OI)(CI)(F)'), ('*' + $script:UserSid + ':(OI)(CI)(RX)'))
        Set-OwnerAdmins $dir
        $r = UicUser @('--site', 'e13', 'ping') @{ UICHECK_STATE_DIR = $root } 120
        Verdict ($r.Code -eq 3 -and $r.Line -eq ('state directory is not owner-only: ' + $dir)) ((Show-Run $r) + '; ' + (Show-Dacl (Get-Dacl $dir)))
    } finally { Remove-Hard $root }
}

# 14. A folder whose DACL you may change but owned by another user (icacls <dir> /setowner <other> as admin) ->
#     `state directory does not belong to the current user: <path>` exit 3. (StateDirectoryGuard.cs:163-166,175-194)
function Item14 {
    $root = New-Dir (Join-Path $script:Work 'e14root')
    $dir = New-Dir (Join-Path $root 'e14')
    try {
        $null = Icacls @($dir, '/grant', ('*' + $script:UserSid + ':(OI)(CI)(F)'))
        Set-OwnerAdmins $dir
        $r = UicUser @('--site', 'e14', 'ping') @{ UICHECK_STATE_DIR = $root } 120
        Verdict ($r.Code -eq 3 -and $r.Line -eq ('state directory does not belong to the current user: ' + $dir)) (Show-Run $r)
    } finally { Remove-Hard $root }
}

# 16. A state folder owned by Administrators (made elevated before uicheck refused elevation) from a normal prompt ->
#     `state directory does not belong to the current user: <path>`; after `takeown /f <folder> /r` -> works.
function Item16 {
    $root = New-Dir (Join-Path $script:Work 'e16root')
    $dir = New-Dir (Join-Path $root 'e16')
    $e = @{ UICHECK_STATE_DIR = $root }
    try {
        $null = Icacls @($dir, '/grant', ('*' + $script:UserSid + ':(OI)(CI)(F)'))
        Set-OwnerAdmins $dir
        $r1 = UicUser @('--site', 'e16', 'ping') $e 120
        $t = Invoke-AsUser 'takeown.exe' @('/f', $dir, '/r') @{} 120
        $r2 = UicUser @('--site', 'e16', 'ping') $e 120
        $ok = $r1.Code -eq 3 -and $r1.Line -eq ('state directory does not belong to the current user: ' + $dir) -and $t.Code -eq 0 -and $null -ne (Get-PingPid $r2)
        Verdict $ok ('before: ' + (Show-Run $r1) + '; takeown: ' + (Show-Run $t) + '; after: ' + (Show-Run $r2))
    } finally {
        $null = UicUser @('--site', 'e16', 'stop') $e 60
        Remove-Hard $root
    }
}

# 45 (owner half). parkDir owned by another user -> refused (`parkDir refused: ...`, the same lines as on Linux:
#     `is not owned by the user`, ParkDirGuard.cs:34).
function Item45Owner {
    $park = New-Dir (Join-Path $script:Work 'e45')
    try {
        $null = Icacls @($park, '/grant', ('*' + $script:UserSid + ':(OI)(CI)(F)'))
        Set-OwnerAdmins $park
        Write-Sites $park
        $r = UicUser @('--site', 'lab', 'park', 'seven', '--name', 'OwnerCheck') @{} 180
        Verdict ($r.Code -eq 2 -and $r.Line -eq ('parkDir refused: is not owned by the user: ' + $park)) (Show-Run $r)
    } finally { Write-Sites; Remove-Hard $park }
}

# 72 (owner half). A file of the park project owned by another account (icacls <file> /setowner <other> as admin) ->
#     refused as not owned (`test project refused: parked file: not owned by the user`, ProjectReason.cs:23,111).
function Item72Owner {
    $file = Join-Path $script:Park 'parked\LabCheck.cs'
    try {
        Set-OwnerAdmins $file
        $r = UicUser @('--site', 'lab', 'run', '--all', '--timeout-seconds', '900') @{} 1200
        Verdict ($r.Line -eq 'test project refused: parked file: not owned by the user') (Show-Run $r)
    } finally { Set-OwnerUser $file }
}

# 73 (owner half). Replace storage-state.json with a file another account owns, then a command that uses the login
#     -> `storage state is not owner-only: <path>`. (login --check, SiteLogin.cs:83-87)
function Item73Owner {
    $file = Join-Path $script:LabState 'storage-state.json'
    try {
        Set-OwnerAdmins $file
        $r = UicUser @('login', 'lab', '--check') @{} 180
        Verdict ($r.Code -eq 3 -and $r.Line -eq ('storage state is not owner-only: ' + $file)) (Show-Run $r)
    } finally { Set-OwnerUser $file }
}

# 35. Another Windows user with the same UICHECK_STATE_DIR -> a state-directory refusal (13/14) or `host unavailable`
#     exit 3, never the first user's answer (inferred; pipes are CurrentUserOnly). (HostChannel.cs:176-183,
#     HostClient.cs:297-315) A shared folder on the system drive both users may reach (the other may read and list),
#     the first user's host warm on it, then ping as the local account uicaccept (random password, schtasks /RU /RP).
#     The account, its rights, its profile and the folder are deleted at the end, always.
#     Only from an interactive elevated console: from an ssh session (session 0) the Task Scheduler never runs a task
#     for the new account (Last Result 267011, 0x41303 not yet run) and a process started as it (Start-Process
#     -Credential) exits at once (seen on a Windows run), so the item answers SKIP there.
function Item35 {
    $session = [System.Diagnostics.Process]::GetCurrentProcess().SessionId
    if (-not [Environment]::UserInteractive -or $session -eq 0) {
        return Skip ('needs -Part elevated from an interactive elevated console (here UserInteractive=' + [Environment]::UserInteractive + ' session=' + $session +
            '): from a non-interactive session the Task Scheduler never runs a task for another account (Last Result 267011) and Start-Process -Credential exits at once')
    }
    $account = 'uicaccept'
    $shared = Join-Path $env:SystemDrive ('uicwa35-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
    $sid = $null
    try {
        if (Get-LocalUser -Name $account -ErrorAction SilentlyContinue) { return Fail ('a local account ' + $account + ' exists already; not touched') }
        $chars = [char[]]'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789'
        $rng = New-Object System.Security.Cryptography.RNGCryptoServiceProvider
        $bytes = New-Object byte[] 24; $rng.GetBytes($bytes)
        $pw = 'Aa1!' + (($bytes | ForEach-Object { $chars[$_ % $chars.Length] }) -join '')
        $user = New-LocalUser -Name $account -Password (ConvertTo-SecureString $pw -AsPlainText -Force) -AccountNeverExpires -PasswordNeverExpires -UserMayNotChangePassword
        $sid = $user.SID.Value
        Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $account
        foreach ($d in @($shared, (Join-Path $shared 'state'), (Join-Path $shared 'config'), (Join-Path $shared 't'), (Join-Path $shared 'bin'))) { [void](New-Dir $d) }
        $null = Icacls @($shared, '/inheritance:r', '/grant:r', ('*' + $script:SystemSid + ':(OI)(CI)(F)'), ('*' + $script:AdminsSid + ':(OI)(CI)(F)'),
            ('*' + $script:UserSid + ':(OI)(CI)(F)'), ('*' + $sid + ':(OI)(CI)(RX)'))
        $null = Icacls @((Join-Path $shared 't'), '/grant', ('*' + $sid + ':(OI)(CI)(M)'))
        $null = Icacls @($shared, '/setowner', ('*' + $script:UserSid), '/t', '/c')
        Write-Sites '' (Join-Path $shared 'config') @('u35')
        # uicheck as the other account sees it: a copy of its folder in the shared one (the user's profile is closed to it).
        Copy-Item -Path (Join-Path (Split-Path -Parent $script:UicheckExe) '*') -Destination (Join-Path $shared 'bin') -Recurse
        $exe = Join-Path (Join-Path $shared 'bin') (Split-Path -Leaf $script:UicheckExe)
        $e = Merge-Env $script:UicEnv @{ UICHECK_STATE_DIR = (Join-Path $shared 'state'); UICHECK_CONFIG_DIR = (Join-Path $shared 'config') }
        Write-Setup '35-account' $true ($account + ' sid=' + $sid + ' (Users); shared ' + $shared + ': ' + (Show-Dacl (Get-Dacl $shared)))
        $first = Invoke-AsUser $exe @('--site', 'u35', 'ping') $e 120
        $firstPid = Get-PingPid $first
        Write-Setup '35-first' ($null -ne $firstPid) ('the first user: ' + (Show-Run $first))
        if ($null -eq $firstPid) { return Fail ('the first user got no host: ' + (Show-Run $first)) }
        # A first probe as the account (whoami): it makes the account's profile and shows the batch logon works before
        # the item's ping; the wait of a first logon is long (Invoke-AsUser).
        $probe = Invoke-AsUser 'whoami.exe' @() @{} 120 $account $pw (Join-Path $shared 't')
        Write-Setup '35-logon' ($probe.Code -eq 0) ('whoami as ' + $account + ': ' + (Show-Run $probe) + ' elevated=' + $probe.Elevated)
        $other = Invoke-AsUser $exe @('--site', 'u35', 'ping') $e 120 $account $pw (Join-Path $shared 't')
        $refused = $other.Code -eq 3 -and ($other.Line -match '^state directory ' -or $other.Line -match '^host unavailable')
        Verdict ($refused -and $other.Line -notmatch 'host pid=') ('first user: ' + (Show-Run $first) + '; uicaccept: ' + (Show-Run $other))
    } finally {
        if (Test-Path -LiteralPath $shared) {
            $exe = Join-Path (Join-Path $shared 'bin') (Split-Path -Leaf $script:UicheckExe)
            $e = Merge-Env $script:UicEnv @{ UICHECK_STATE_DIR = (Join-Path $shared 'state'); UICHECK_CONFIG_DIR = (Join-Path $shared 'config') }
            try { $null = Invoke-AsUser $exe @('--site', 'u35', 'stop') $e 60 } catch { }
        }
        if ($sid) {
            $null = Ctl @('lsa-remove', $sid)
            Remove-LocalUser -SID $sid -ErrorAction SilentlyContinue
            $null = Wait-Until {
                $p = Get-CimInstance -ClassName Win32_UserProfile -Filter ("SID='" + $sid + "'")
                if ($null -eq $p) { return $true }
                try { $p | Remove-CimInstance -ErrorAction Stop } catch { }
                $null -eq (Get-CimInstance -ClassName Win32_UserProfile -Filter ("SID='" + $sid + "'"))
            } 60 2000
            $left = Get-CimInstance -ClassName Win32_UserProfile -Filter ("SID='" + $sid + "'")
            if ($left) { Write-Result '35-cleanup' 'FAIL' ('the profile of uicaccept stays: ' + $left.LocalPath) }
        }
        Remove-Hard $shared
    }
}

# 71. A park on a second NTFS drive (D:\parks\x) with the drive root's stock permissions -> refused (a parent others
#     can change); remove Authenticated Users' Modify from D:\ (keep it on the folders that need it) -> works.
#     The drive: a 64 MB VHDX made by diskpart, detached and deleted at the end, always. parks\x is made by the user.
function Item71 {
    $vhd = Join-Path $script:Work 'e71.vhdx'
    $used = @([IO.DriveInfo]::GetDrives() | ForEach-Object { $_.Name.Substring(0, 1).ToUpperInvariant() })
    $letter = @('Z', 'Y', 'X', 'W', 'V', 'U', 'T', 'S', 'R', 'Q', 'P') | Where-Object { $used -notcontains $_ } | Select-Object -First 1
    if (-not $letter) { return Skip 'no free drive letter' }
    $attached = $false
    try {
        $dp = Join-Path $script:Work 'e71-make.txt'
        [IO.File]::WriteAllText($dp, ("create vdisk file=`"$vhd`" maximum=64 type=expandable`r`nselect vdisk file=`"$vhd`"`r`nattach vdisk`r`n" +
            "create partition primary`r`nformat fs=ntfs quick label=UICWA71`r`nassign letter=$letter`r`nexit`r`n"), [Text.Encoding]::ASCII)
        $d = Invoke-Exe 'diskpart.exe' @('/s', $dp) @{} 300
        $attached = Test-Path -LiteralPath $vhd
        $root = $letter + ':\'
        if (-not (Wait-Until { Test-Path -LiteralPath $root } 60)) { return Fail ('the drive did not come: ' + (Show-Run $d) + ' ' + $d.Out) }
        $parks = $letter + ':\parks'
        $x = $parks + '\x'
        $mk = Invoke-AsUser 'cmd.exe' @('/c', 'mkdir', $x) @{} 60
        if (-not (Test-Path -LiteralPath $x)) { return Fail ('the user could not make ' + $x + ': ' + (Show-Run $mk)) }
        $rootAcl = Show-Dacl (Get-Dacl $root)
        Write-Sites $x
        $r1 = UicUser @('--site', 'lab', 'park', 'seven', '--name', 'DriveCheck') @{} 180
        $null = Icacls @($parks, '/grant', ('*' + $script:UserSid + ':(OI)(CI)(F)'))
        $null = Icacls @($root, '/remove:g', ('*' + $script:AuthUsersSid))
        $r2 = UicUser @('--site', 'lab', 'park', 'seven', '--name', 'DriveCheck') @{} 180
        Verdict ($r1.Code -eq 2 -and $r1.Line -match '^parkDir refused: ' -and $r2.Code -eq 0 -and $r2.Line -match '^parked ') (
            'stock root: ' + (Show-Run $r1) + '; root was ' + $rootAcl + '; tightened: ' + (Show-Run $r2))
    } finally {
        Write-Sites
        if ($attached) {
            $dp = Join-Path $script:Work 'e71-drop.txt'
            [IO.File]::WriteAllText($dp, ("select vdisk file=`"$vhd`"`r`ndetach vdisk`r`nexit`r`n"), [Text.Encoding]::ASCII)
            $null = Invoke-Exe 'diskpart.exe' @('/s', $dp) @{} 300
            Remove-Item -LiteralPath $vhd -Force -ErrorAction SilentlyContinue
            if (Test-Path -LiteralPath $vhd) { Write-Result '71-cleanup' 'FAIL' ('the VHDX stays: ' + $vhd) }
        }
        foreach ($f in @('e71-make.txt', 'e71-drop.txt')) { Remove-Item -LiteralPath (Join-Path $script:Work $f) -Force -ErrorAction SilentlyContinue }
    }
}
