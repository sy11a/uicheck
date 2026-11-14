# The shared helpers of acceptance.ps1 (Windows PowerShell 5.1). Dot-sourced; ASCII only (5.1 reads a file without
# a BOM in the ANSI code page).

$script:Utf8 = New-Object System.Text.UTF8Encoding($false)
$script:EveryoneSid = 'S-1-1-0'
$script:AuthUsersSid = 'S-1-5-11'
$script:AdminsSid = 'S-1-5-32-544'
$script:SystemSid = 'S-1-5-18'

# ---- results -------------------------------------------------------------------------------------------------------

function New-Outcome([string]$Status, [string]$Seen) {
    [pscustomobject]@{ UicOutcome = $true; Status = $Status; Seen = $Seen }
}
function Pass([string]$Seen) { New-Outcome 'PASS' $Seen }
function Fail([string]$Seen) { New-Outcome 'FAIL' $Seen }
function Skip([string]$Seen) { New-Outcome 'SKIP' $Seen }
function Verdict([bool]$Ok, [string]$Seen) { if ($Ok) { Pass $Seen } else { Fail $Seen } }

function Write-Result([string]$Item, [string]$Status, [string]$Seen) {
    $text = ($Seen -replace '[\t\r\n]+', ' ').Trim()
    if ($text.Length -gt 700) { $text = $text.Substring(0, 700) + '...' }
    $line = $Item + "`t" + $Status + "`t" + $text
    [Console]::Out.WriteLine($line)
    [IO.File]::AppendAllText($script:ResultsFile, $line + "`r`n", $script:Utf8)
}

# Runs one checklist item: the body returns an outcome (the last one it emits counts); any exception is a FAIL with
# the harness's own error, never a stop of the run.
function Invoke-Check([string]$Item, [scriptblock]$Body) {
    $outcome = $null
    try {
        $emitted = @(& $Body)
        $outcome = $emitted | Where-Object { $null -ne $_ -and $_.PSObject.Properties['UicOutcome'] } | Select-Object -Last 1
        if ($null -eq $outcome) { $outcome = Fail 'harness error: the item returned no outcome' }
    } catch {
        $outcome = Fail ('harness error: ' + $_.Exception.Message + ' (line ' + $_.InvocationInfo.ScriptLineNumber + ')')
    }
    Write-Result $Item $outcome.Status $outcome.Seen
}

function Skip-All([string[]]$Items, [string]$Why) {
    foreach ($item in $Items) { Write-Result $item 'SKIP' $Why }
}

# ---- processes -----------------------------------------------------------------------------------------------------

# One argument quoted the way CommandLineToArgvW and the C runtime read it back.
function ConvertTo-WinArg([string]$Value) {
    if ($Value.Length -gt 0 -and $Value -notmatch '[\s"]') { return $Value }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append('"')
    $slashes = 0
    foreach ($ch in $Value.ToCharArray()) {
        if ($ch -eq [char]'\') { $slashes++; continue }
        if ($ch -eq [char]'"') { [void]$sb.Append('\' * ($slashes * 2 + 1)); [void]$sb.Append('"'); $slashes = 0; continue }
        if ($slashes -gt 0) { [void]$sb.Append('\' * $slashes) }
        [void]$sb.Append($ch); $slashes = 0
    }
    if ($slashes -gt 0) { [void]$sb.Append('\' * ($slashes * 2)) }
    [void]$sb.Append('"')
    $sb.ToString()
}
function Join-WinArgs([string[]]$Arguments) {
    if ($null -eq $Arguments) { return '' }
    (@($Arguments) | ForEach-Object { ConvertTo-WinArg $_ }) -join ' '
}

function Merge-Env([hashtable]$Base, [hashtable]$More) {
    $merged = @{}
    if ($Base) { foreach ($k in $Base.Keys) { $merged[$k] = $Base[$k] } }
    if ($More) { foreach ($k in $More.Keys) { $merged[$k] = $More[$k] } }
    $merged
}

# Starts a program without a window, stdin closed, stdout and stderr read in the background. A null value in Env
# removes the variable.
function Start-Exe([string]$File, [string[]]$Arguments, [hashtable]$Vars = @{}, [string]$WorkDir = $script:Work) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $File
    $psi.Arguments = Join-WinArgs $Arguments
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardInput = $true
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = $WorkDir
    $psi.StandardOutputEncoding = $script:Utf8
    $psi.StandardErrorEncoding = $script:Utf8
    foreach ($k in $Vars.Keys) {
        if ($null -eq $Vars[$k]) { $psi.EnvironmentVariables.Remove($k) } else { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    }
    $p = [System.Diagnostics.Process]::Start($psi)
    $p.StandardInput.Close()
    [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync(); Started = Get-Date }
}

function Wait-Exe($Handle, [int]$TimeoutSec = 300) {
    $p = $Handle.Process
    $timedOut = -not $p.WaitForExit($TimeoutSec * 1000)
    if ($timedOut) {
        $kill = [System.Diagnostics.Process]::Start((New-Object System.Diagnostics.ProcessStartInfo('taskkill.exe', ('/F /T /PID ' + $p.Id)) -Property @{ UseShellExecute = $false; CreateNoWindow = $true }))
        [void]$kill.WaitForExit(15000); [void]$p.WaitForExit(15000)
    }
    [void]$Handle.Out.Wait(15000); [void]$Handle.Err.Wait(15000)
    $out = ''; $err = ''
    if ($Handle.Out.IsCompleted) { $out = $Handle.Out.Result }
    if ($Handle.Err.IsCompleted) { $err = $Handle.Err.Result }
    $code = -1
    if ($p.HasExited) { $code = $p.ExitCode }
    New-RunResult $code $out $err $timedOut
}

function New-RunResult([int]$Code, [string]$Out, [string]$Err, [bool]$TimedOut) {
    $line = ''
    $first = @(($Out -split "`r?`n") | Where-Object { $_.Trim().Length -gt 0 })
    if ($first.Count -gt 0) { $line = $first[0].TrimEnd() }
    [pscustomobject]@{ Code = $Code; Out = $Out; Err = $Err; TimedOut = $TimedOut; Line = $line; Elevated = $null }
}

function Invoke-Exe([string]$File, [string[]]$Arguments, [hashtable]$Vars = @{}, [int]$TimeoutSec = 300, [string]$WorkDir = $script:Work) {
    Wait-Exe (Start-Exe $File $Arguments $Vars $WorkDir) $TimeoutSec
}

# What a run showed, on one line.
function Show-Run($R) {
    $err = @(($R.Err -split "`r?`n") | Where-Object { $_.Trim().Length -gt 0 } | Select-Object -First 2) -join ' | '
    $text = 'exit=' + $R.Code + ' out="' + $R.Line + '"'
    if ($err) { $text += ' err="' + $err + '"' }
    if ($R.TimedOut) { $text += ' TIMED OUT' }
    $text
}

# uicheck with the harness's environment (UicEnv) and more variables.
function Uic([string[]]$A, [hashtable]$Vars = @{}, [int]$TimeoutSec = 300) {
    Invoke-Exe $script:UicheckExe $A (Merge-Env $script:UicEnv $Vars) $TimeoutSec
}
function Start-Uic([string[]]$A, [hashtable]$Vars = @{}) {
    Start-Exe $script:UicheckExe $A (Merge-Env $script:UicEnv $Vars)
}

function Get-PingPid($R) {
    if ($R.Code -eq 0 -and $R.Line -match '^host pid=(\d+) up=\d+s sessions=\d+$') { return [int]$Matches[1] }
    return $null
}

function Test-Elevated {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Ctl([string[]]$A) { Invoke-Exe $script:CtlExe $A @{} 60 }

function Build-Ctl {
    if (Test-Path -LiteralPath $script:CtlExe) { return }
    $source = [IO.File]::ReadAllText((Join-Path $script:LibDir 'UicwaCtl.cs.txt'))
    Add-Type -TypeDefinition $source -Language CSharp -OutputAssembly $script:CtlExe -OutputType ConsoleApplication
}

# ---- the process tree ----------------------------------------------------------------------------------------------

# The processes of a run by role. The run starts `dotnet test Parked.csproj` (RunArguments.cs:62-96; the template is
# NUnit3TestAdapter on Microsoft.NET.Test.Sdk, IsTestingPlatformApplication=false), and the tests run inside a
# dotnet.exe: `dotnet exec --runtimeconfig Parked.runtimeconfig.json --depsfile Parked.deps.json ... testhost.dll`
# (VSTest) or `dotnet exec Parked.dll` (Microsoft.Testing.Platform); the second VM round saw no separate test exe. So
# the test process is matched by its command line, or as the dotnet.exe that started Playwright's node; a Parked.exe
# or testhost.exe counts too. "dotnet" is every other dotnet.exe (the CLI, MSBuild, vstest.console). Playwright's
# headless Chromium is chrome-headless-shell.exe.
$script:Roles = [ordered]@{
    dotnet = @('dotnet.exe'); test = @('Parked.exe', 'testhost.exe'); node = @('node.exe')
    browser = @('chrome-headless-shell.exe', 'chrome.exe')
}
function Test-TestProc($P, $Processes) {
    if ($script:Roles.test -contains $P.Name) { return $true }
    if ($P.Name -ne 'dotnet.exe') { return $false }
    $cmd = [string]$P.CommandLine
    if ($cmd -match '(?i)testhost\.dll|Parked\.runtimeconfig\.json|Parked\.deps\.json') { return $true }
    if ($cmd -match '(?i)\bexec\b.*Parked\.dll' -and $cmd -notmatch '(?i)vstest\.console|MSBuild\.dll') { return $true }
    @($Processes | Where-Object { $_.Name -eq 'node.exe' -and $_.ParentId -eq $P.Id }).Count -gt 0
}
function Get-Role($Processes, [string]$Role) {
    $all = @($Processes)
    switch ($Role) {
        'test' { return @($all | Where-Object { Test-TestProc $_ $all }) }
        'dotnet' { return @($all | Where-Object { $_.Name -eq 'dotnet.exe' -and -not (Test-TestProc $_ $all) }) }
    }
    $names = $script:Roles[$Role]
    @($all | Where-Object { $names -contains $_.Name })
}
# The roles with no process in the list.
function Get-MissingRoles($Processes, [string[]]$Roles) {
    @($Roles | Where-Object { @(Get-Role $Processes $_).Count -eq 0 })
}

# The pid in <state>\host.pid (HostPaths.cs:22,55; HostLock.cs:101-105), or 0. The warm host a run starts (or finds)
# is a uicheck.exe below the run's uicheck.exe by parent id, with its own node and browser: it outlives the run by
# design and is no child of the run.
function Get-HostPid([string]$StateDir) {
    $file = Join-Path $StateDir 'host.pid'
    if (-not (Test-Path -LiteralPath $file)) { return 0 }
    try { $text = (Read-SharedText $file).Trim() } catch { return 0 }
    $n = 0
    if ([int]::TryParse($text, [ref]$n)) { return $n }
    0
}

# The host and every process below it, as ids.
function Get-HostTreeIds([string]$StateDir) {
    $ids = @{}
    $hostPid = Get-HostPid $StateDir
    if ($hostPid -gt 0) {
        $ids[$hostPid] = $true
        foreach ($p in @(Get-Descendants $hostPid)) { $ids[$p.Id] = $true }
    }
    $ids
}

# The processes of a list without those of the host tree (Get-HostTreeIds).
function Remove-HostTree($Processes, [hashtable]$HostIds) {
    @($Processes | Where-Object { $null -ne $_ -and $null -ne $_.Id -and -not $HostIds.ContainsKey($_.Id) })
}

# The run's own tree: every process below Root, the subtree of the warm host of StateDir pruned. The host is pruned
# by host.pid and, before host.pid is written, as any uicheck.exe below the run (the run starts no other).
function Get-RunTree([int]$Root, [string]$StateDir) {
    $hostPid = Get-HostPid $StateDir
    $prune = @()
    if ($hostPid -gt 0) { $prune = @($hostPid) }
    @(Get-Descendants $Root $prune @([IO.Path]::GetFileName($script:UicheckExe)))
}

# Samples the run's tree below Root (Get-RunTree) every second until every role of Roles is there in one sample,
# Ended holds or TimeoutSec passes. Returns Ready, Tree (the sample that held every role, else the last non-empty
# one), Seen (every process of any sample) and Names (every name seen).
function Watch-RunTree([int]$Root, [string[]]$Roles, [scriptblock]$Ended, [int]$TimeoutSec = 600) {
    $seen = @{}; $names = @{}; $last = @(); $ready = $false
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ($true) {
        $tree = @(Get-RunTree $Root $script:LabState)
        foreach ($p in $tree) { $seen[[string]$p.Id + '@' + [string]$p.Created] = $p; $names[$p.Name] = $true }
        if ($tree.Count -gt 0) { $last = $tree }
        if ($tree.Count -gt 0 -and @(Get-MissingRoles $tree $Roles).Count -eq 0) { $ready = $true; break }
        if ((& $Ended) -or (Get-Date) -ge $deadline) { break }
        Start-Sleep -Milliseconds 1000
    }
    [pscustomobject]@{ Ready = $ready; Tree = @($last); Seen = @($seen.Values); Names = (@($names.Keys | Sort-Object) -join ',') }
}

# The command lines of the dotnet.exe of a list, cut short: what the test role was matched against.
function Show-DotnetCommands($Processes) {
    (@($Processes) | Where-Object { $_.Name -eq 'dotnet.exe' } | ForEach-Object {
        $cmd = ([string]$_.CommandLine) -replace '\s+', ' '
        if ($cmd.Length -gt 110) { $cmd = $cmd.Substring(0, 110) + '~' }
        [string]$_.Id + '="' + $cmd + '"'
    }) -join ' '
}

# Every process below Root (by parent id, a child never older than its parent), with name, parent, command line and
# creation time; the processes of Prune and of PruneNames and everything below them left out.
function Get-Descendants([int]$Root, [int[]]$Prune = @(), [string[]]$PruneNames = @()) {
    $all = @(Get-CimInstance -ClassName Win32_Process -Property ProcessId, ParentProcessId, Name, CreationDate, CommandLine)
    $byId = @{}; $kids = @{}
    foreach ($p in $all) {
        $byId[[int]$p.ProcessId] = $p
        $parent = [int]$p.ParentProcessId
        if (-not $kids.ContainsKey($parent)) { $kids[$parent] = New-Object System.Collections.ArrayList }
        [void]$kids[$parent].Add($p)
    }
    $found = New-Object System.Collections.ArrayList
    if (-not $byId.ContainsKey($Root)) { return @() }
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($byId[$Root])
    $seen = @{ $Root = $true }
    while ($queue.Count -gt 0) {
        $node = $queue.Dequeue()
        $id = [int]$node.ProcessId
        if (-not $kids.ContainsKey($id)) { continue }
        foreach ($child in $kids[$id]) {
            $cid = [int]$child.ProcessId
            if ($seen.ContainsKey($cid) -or $child.CreationDate -lt $node.CreationDate -or $Prune -contains $cid -or $PruneNames -contains [string]$child.Name) { continue }
            $seen[$cid] = $true
            [void]$found.Add([pscustomobject]@{ Id = $cid; ParentId = $id; Name = [string]$child.Name; CommandLine = [string]$child.CommandLine; Created = $child.CreationDate })
            $queue.Enqueue($child)
        }
    }
    @($found)
}

# The processes of a list that still run (the same id and creation time).
function Get-Alive($Processes) {
    $now = @{}
    foreach ($p in @(Get-CimInstance -ClassName Win32_Process -Property ProcessId, CreationDate)) { $now[[int]$p.ProcessId] = $p.CreationDate }
    @($Processes | Where-Object { $null -ne $_ -and $null -ne $_.Id -and $now.ContainsKey($_.Id) -and $now[$_.Id] -eq $_.Created })
}

function Show-Procs($Processes) {
    $all = @($Processes)
    (@($all) | ForEach-Object { $n = $_.Name; if ($n -eq 'dotnet.exe' -and (Test-TestProc $_ $all)) { $n += '[test]' }; $n + ':' + $_.Id }) -join ','
}

# ---- files, links, ACLs --------------------------------------------------------------------------------------------

function New-Dir([string]$Path) { [void][IO.Directory]::CreateDirectory($Path); $Path }

# The text of a file another process holds open for writing (host.log, a journal): ReadAllText and Get-Content open
# it with FileShare.Read and fail; this opens it with FileShare.ReadWrite (and Delete).
function Read-SharedText([string]$Path) {
    $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
    try {
        $reader = New-Object System.IO.StreamReader($stream, $script:Utf8, $true)
        try { $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}
function Read-SharedLines([string]$Path) {
    @((Read-SharedText $Path) -split "`r?`n" | Where-Object { $_.Length -gt 0 })
}

function Test-Link([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    $item = Get-Item -LiteralPath $Path -Force
    ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0
}

# Deletes a tree without ever following a junction or a symbolic link (Remove-Item -Recurse of 5.1 follows a
# junction): a link is removed as a link, read-only flags are cleared.
function Remove-Tree([string]$Path) {
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return }
    $item = Get-Item -LiteralPath $Path -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        if ($item.PSIsContainer) { [IO.Directory]::Delete($Path, $false) } else { $item.Attributes = 'Normal'; [IO.File]::Delete($Path) }
        return
    }
    if (-not $item.PSIsContainer) { $item.Attributes = 'Normal'; [IO.File]::Delete($Path); return }
    foreach ($child in @(Get-ChildItem -LiteralPath $Path -Force)) { Remove-Tree $child.FullName }
    [IO.Directory]::Delete($Path, $false)
}

# A link by mklink (cmd): /J a junction, /D a directory symbolic link, no switch a file symbolic link. True when made.
function New-Link([string]$Switch, [string]$Link, [string]$Target) {
    $a = @('/c', 'mklink')
    if ($Switch) { $a += $Switch }
    $a += @($Link, $Target)
    $r = Invoke-Exe 'cmd.exe' $a @{} 30
    $script:LastLinkOutput = ($r.Out + ' ' + $r.Err).Trim()
    ($r.Code -eq 0) -and (Test-Link $Link)
}

function Icacls([string[]]$A) {
    $r = Invoke-Exe 'icacls.exe' $A @{} 120
    if ($r.Code -ne 0) { throw ('icacls ' + ($A -join ' ') + ': ' + (Show-Run $r)) }
    $r
}

function Get-SecurityOf([string]$Path) {
    if ([IO.Directory]::Exists($Path)) { return [IO.Directory]::GetAccessControl($Path) }
    [IO.File]::GetAccessControl($Path)
}

# The DACL as rules: SID, rights, inheritance and propagation flags, inherited or not; and whether it is protected.
function Get-Dacl([string]$Path) {
    $sec = Get-SecurityOf $Path
    $rules = @($sec.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier]) | ForEach-Object {
        [pscustomobject]@{
            Sid = $_.IdentityReference.Value; Rights = $_.FileSystemRights; Type = [string]$_.AccessControlType
            Inheritance = $_.InheritanceFlags; Propagation = $_.PropagationFlags; Inherited = $_.IsInherited
        }
    })
    [pscustomobject]@{
        Protected = $sec.AreAccessRulesProtected
        Owner = $sec.GetOwner([Security.Principal.SecurityIdentifier]).Value
        Rules = $rules
    }
}

function Show-Dacl($Dacl) {
    $rules = @($Dacl.Rules | ForEach-Object {
        $flags = ''
        if ($_.Inherited) { $flags = '(I)' }
        $_.Sid + ':' + $_.Type + ':' + $_.Rights + ':' + $_.Inheritance + ':' + $_.Propagation + $flags
    }) -join '; '
    'owner=' + $Dacl.Owner + ' protected=' + $Dacl.Protected + ' [' + $rules + ']'
}

function Get-Sddl([string]$Path) { (Get-SecurityOf $Path).GetSecurityDescriptorSddlForm('Access') }

function Set-Sddl([string]$Path, [string]$Sddl) {
    $sec = Get-SecurityOf $Path
    $sec.SetSecurityDescriptorSddlForm($Sddl, 'Access')
    if ([IO.Directory]::Exists($Path)) { [IO.Directory]::SetAccessControl($Path, $sec) } else { [IO.File]::SetAccessControl($Path, $sec) }
}

# The owner-only DACL the state guard sets (StateDirectoryGuard.cs:192-207): protected, one explicit allow rule,
# the user, FullControl, ContainerInherit|ObjectInherit, no propagation flag.
function Test-UserOnlyDir($Dacl) {
    $Dacl.Protected -and @($Dacl.Rules).Count -eq 1 -and $Dacl.Rules[0].Sid -eq $script:UserSid -and
        $Dacl.Rules[0].Type -eq 'Allow' -and -not $Dacl.Rules[0].Inherited -and
        $Dacl.Rules[0].Rights -eq [Security.AccessControl.FileSystemRights]::FullControl -and
        $Dacl.Rules[0].Inheritance -eq ([Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit') -and
        $Dacl.Rules[0].Propagation -eq [Security.AccessControl.PropagationFlags]::None
}

# A file whose rules are all inherited and all of the user (the ACL of an owner-only folder).
function Test-InheritedUserOnly($Dacl) {
    @($Dacl.Rules).Count -ge 1 -and -not $Dacl.Protected -and
        @($Dacl.Rules | Where-Object { -not $_.Inherited -or $_.Sid -ne $script:UserSid }).Count -eq 0
}

# The pipe name of a state directory on Windows (HostPaths.cs:59-61,149-154): uicheck- and the first 8 bytes of the
# SHA-256 of the UTF-8 of the full path in upper case, as lower-case hex.
function Get-PipeName([string]$StateDir) {
    $full = [IO.Path]::GetFullPath($StateDir).TrimEnd('\')
    $sha = [Security.Cryptography.SHA256]::Create()
    $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($full.ToUpperInvariant()))
    'uicheck-' + ((0..7 | ForEach-Object { $hash[$_].ToString('x2') }) -join '')
}

function Get-UicheckPipes {
    @([IO.Directory]::GetFiles('\\.\pipe\') | ForEach-Object { $_.Substring(9) } | Where-Object { $_ -like 'uicheck-*' })
}

function Find-GitWorkTree([string]$Path) {
    $dir = [IO.Path]::GetFullPath($Path)
    while ($dir) {
        if (Test-Path -LiteralPath (Join-Path $dir '.git')) { return $dir }
        $parent = [IO.Path]::GetDirectoryName($dir)
        if ($parent -eq $dir) { break }
        $dir = $parent
    }
    $null
}

function Wait-Until([scriptblock]$Condition, [int]$TimeoutSec, [int]$StepMs = 500) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds $StepMs
    }
    [bool](& $Condition)
}

# ---- runs as the non-elevated user, from the elevated part -------------------------------------------------------

# The runner of a scheduled task: reads a request (program, arguments, variables, timeout, folder), runs it, writes
# the result as JSON and then a done file. It runs as the user the task names (/RL LIMITED: not elevated).
$script:TaskRunner = @'
param([string]$Req)
$ErrorActionPreference = 'Continue'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$result = @{ code = -1; out = ''; err = ''; timedOut = $false; elevated = $false; error = '' }
try { [IO.File]::WriteAllText($Req + '.started', ([Security.Principal.WindowsIdentity]::GetCurrent().Name + ' ' + (Get-Location).Path), $utf8) } catch { }
try {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    $result.elevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $r = [IO.File]::ReadAllText($Req) | ConvertFrom-Json
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $r.file
    $psi.Arguments = $r.args
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardInput = $true
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = $r.dir
    $psi.StandardOutputEncoding = $utf8; $psi.StandardErrorEncoding = $utf8
    foreach ($prop in $r.env.PSObject.Properties) {
        if ($null -eq $prop.Value) { $psi.EnvironmentVariables.Remove($prop.Name) } else { $psi.EnvironmentVariables[$prop.Name] = [string]$prop.Value }
    }
    $p = [System.Diagnostics.Process]::Start($psi)
    $p.StandardInput.Close()
    $o = $p.StandardOutput.ReadToEndAsync(); $e = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit([int]$r.timeout * 1000)) { $result.timedOut = $true; & taskkill.exe /F /T /PID $p.Id | Out-Null; [void]$p.WaitForExit(15000) }
    [void]$o.Wait(15000); [void]$e.Wait(15000)
    if ($o.IsCompleted) { $result.out = $o.Result }
    if ($e.IsCompleted) { $result.err = $e.Result }
    if ($p.HasExited) { $result.code = $p.ExitCode }
} catch {
    $result.error = $_.Exception.Message
}
[IO.File]::WriteAllText($Req + '.result.json', ($result | ConvertTo-Json), $utf8)
[IO.File]::WriteAllText($Req + '.done', 'done', $utf8)
'@

# Runs a program as a user through a one-off scheduled task: /RL LIMITED /IT /RU <current user> by default, or
# another account with its password (/RP). The task folder must be readable (and writable for the result) by that
# account. Returns the same shape as Invoke-Exe, plus Elevated (what the task's token was).
function Invoke-AsUser([string]$File, [string[]]$Arguments, [hashtable]$Vars = @{}, [int]$TimeoutSec = 300,
        [string]$RunAs = $script:UserName, [string]$Password = $null, [string]$TaskDir = $script:TaskDir) {
    [void](New-Dir $TaskDir)
    $runner = Join-Path $TaskDir 'r.ps1'
    # Written each time: a runner of an earlier version of the harness in the same -Work is replaced.
    [IO.File]::WriteAllText($runner, $script:TaskRunner, $script:Utf8)
    $id = [guid]::NewGuid().ToString('N').Substring(0, 8)
    $req = Join-Path $TaskDir ($id + '.json')
    $envObject = @{}
    foreach ($k in $Vars.Keys) { $envObject[$k] = $Vars[$k] }
    $request = @{ file = $File; args = (Join-WinArgs $Arguments); env = $envObject; timeout = $TimeoutSec; dir = $TaskDir }
    [IO.File]::WriteAllText($req, ($request | ConvertTo-Json -Depth 4), $script:Utf8)
    $tr = 'powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $runner + '" "' + $req + '"'
    if ($tr.Length -gt 261) { throw ('the task command is longer than 261 characters (use a shorter -Work): ' + $tr.Length) }
    $name = 'uicwa-' + $id
    $create = @('/Create', '/TN', $name, '/TR', $tr, '/SC', 'ONCE', '/ST', '00:00', '/RL', 'LIMITED', '/RU', $RunAs, '/F')
    if ($Password) { $create += @('/RP', $Password) } else { $create += '/IT' }
    # Another account logs on as a batch job for the first time: its profile is made then, which takes minutes.
    $wait = $TimeoutSec + 120
    if ($Password) { $wait = $TimeoutSec + 900 }
    try {
        $made = Invoke-Exe 'schtasks.exe' $create @{} 60
        if ($made.Code -ne 0) { throw ('schtasks /Create: ' + (Show-Run $made)) }
        $ran = Invoke-Exe 'schtasks.exe' @('/Run', '/TN', $name) @{} 60
        if ($ran.Code -ne 0) { throw ('schtasks /Run: ' + (Show-Run $ran)) }
        $done = Wait-Until { Test-Path -LiteralPath ($req + '.done') } $wait 1000
        if (-not $done) {
            $state = Get-TaskState $name
            $null = Invoke-Exe 'schtasks.exe' @('/End', '/TN', $name) @{} 60
            $started = 'no'
            if (Test-Path -LiteralPath ($req + '.started')) { $started = 'yes (' + ([IO.File]::ReadAllText($req + '.started')).Trim() + ')' }
            throw ('the task ' + $name + ' as ' + $RunAs + ' wrote no done file in ' + $wait + ' s; runner started=' + $started + '; ' + $state)
        }
        $j = [IO.File]::ReadAllText($req + '.result.json') | ConvertFrom-Json
        if ($j.error) { throw ('the task runner failed: ' + $j.error) }
        $r = New-RunResult ([int]$j.code) ([string]$j.out) ([string]$j.err) ([bool]$j.timedOut)
        $r.Elevated = [bool]$j.elevated
        $r
    } finally {
        $null = Invoke-Exe 'schtasks.exe' @('/Delete', '/TN', $name, '/F') @{} 60
        foreach ($f in @($req, ($req + '.result.json'), ($req + '.done'), ($req + '.started'))) { if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force } }
    }
}

# What the Task Scheduler says of a task: its Status, Last Run Time and Last Result (0x41301 running, 0x41303 not
# yet run, 0x8007052F/0x80070569 a logon refused or no batch logon right, 0x1 the action failed).
function Get-TaskState([string]$Name) {
    $q = Invoke-Exe 'schtasks.exe' @('/Query', '/TN', $Name, '/V', '/FO', 'LIST') @{} 60
    if ($q.Code -ne 0) { return ('schtasks /Query: ' + (Show-Run $q)) }
    $keep = @($q.Out -split "`r?`n" | Where-Object { $_ -match '^(Status|Last Run Time|Last Result|Run As User|Logon Mode|Start In):' } | ForEach-Object { ($_ -replace '\s+', ' ').Trim() })
    'task: ' + ($keep -join '; ')
}

# uicheck as the non-elevated user (elevated part).
function UicUser([string[]]$A, [hashtable]$Vars = @{}, [int]$TimeoutSec = 300) {
    $r = Invoke-AsUser $script:UicheckExe $A (Merge-Env $script:UicEnv $Vars) $TimeoutSec
    if ($r.Elevated) { throw 'the LIMITED task ran elevated: the item cannot be checked' }
    $r
}
