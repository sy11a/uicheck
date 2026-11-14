# Windows acceptance harness

This harness runs the 40 items of `docs/cases/0001-uicheck/windows-run.md` that the test suite does not cover. It is
meant for a Windows 11 machine with Windows PowerShell 5.1, `dotnet` (default `C:\dotnet`, or `DOTNET_ROOT`), and a
checkout of this repository that has been restored and built once (the harness builds the fixture host and packs
`Uicheck.Testing` from it, with `--no-restore` when the project is restored already).

The harness was written on Linux. Its first Windows runs (Windows 11 Pro, Windows PowerShell 5.1) found the harness
errors that this version fixes; see "Notes on Windows PowerShell 5.1 and the machine" below.

## What it covers

| Part | Runs as | Items |
|---|---|---|
| `own` | non-elevated (a `/RL LIMITED` scheduled task) | 1, 2, 7, 8, 9, 10, 11, 12, 23, 25, 26, 27, 28, 29, 34, 36, 37, 39, 42, 43, 44, 45 (writable), 47, 48, 49, 55, 56, 57, 58, 64, 65, 66, 67, 68, 70, 72 (writable), 73 (writable) |
| `elevated` | an elevated shell; uicheck itself runs non-elevated through `schtasks /RL LIMITED /IT` where the item needs it | 13, 14, 15, 16, 35, 45 (owner), 71, 72 (owner), 73 (owner) |
| `console` | non-elevated, with an interactive desktop | 30, 31, 33 (the Ctrl+C half), 50, 51, 52 |

Each item is a function in `lib/` that does its setup, runs uicheck, compares the result with the line or effect in
the checklist, and cleans up in a `finally`. The comment above each function quotes the checklist text and the
code it cites. Where the checklist says "(inferred)", the comment says so too, and so do the checks the harness
adds to make an item concrete (for example, which command "uses the login").

Output: one line per item on stdout, and the same line appended to `<Work>\results.tsv`:
`<item>\t<PASS|FAIL|SKIP>\t<what was seen>`. `results.tsv` is appended across runs, so each part starts with a header
line `#part:<part>\tSTART\t<time> uicheck=<path> elevated=<bool>`; the lines of one run are those after its header.
The ids `45w`/`45o`, `72w`/`72o` and `73w`/`73o` are the writable and owner halves. Lines named `setup:<step>` report
the scene's setup (lab, login, seven, park-project, and for item 35: 35-account, 35-first, 35-logon). A
`<n>-cleanup` line means a cleanup step failed. The run never stops on a failure.

## How to run

The parts share `-Work`. Run `own` first, because it builds the scene that `elevated` and `console` reuse.

```powershell
# own: non-elevated, through a limited scheduled task
schtasks /Create /TN uicwa-own /SC ONCE /ST 00:00 /RL LIMITED /IT /RU "$env:USERDOMAIN\$env:USERNAME" /F `
  /TR "powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\src\uicheck\tests\Uicheck.WindowsAcceptance\acceptance.ps1 -Uicheck C:\uic\uicheck.exe -Work C:\Users\me\AppData\Local\uicwa -Part own"
schtasks /Run /TN uicwa-own
# ... wait until results.tsv stops growing, then: schtasks /Delete /TN uicwa-own /F

# elevated: in an elevated Windows PowerShell
powershell -NoProfile -ExecutionPolicy Bypass -File ...\acceptance.ps1 -Uicheck C:\uic\uicheck.exe -Work C:\Users\me\AppData\Local\uicwa -Part elevated

# console: non-elevated, in the interactive session (a limited /IT task, as for own)
... acceptance.ps1 -Uicheck C:\uic\uicheck.exe -Work C:\Users\me\AppData\Local\uicwa -Part console
```

Optional parameters:
- `-Repo`: the repository root. Default: two levels above the script.
- `-DotnetRoot`: default `DOTNET_ROOT`, else `C:\dotnet`.
- `-MinGit`: default `C:\tools\mingit\cmd`. It is added to `PATH` when present.
- `-LabHost`: a fixture host built already (`Uicheck.WindowsAcceptance.Host.dll`, or its folder). Without it the
  harness builds the host into `<Work>\bin\host` once.

Choose a `-Work` under your profile (for example `%LOCALAPPDATA%\uicwa`). A `-Work` inside a git work tree is
refused. A `-Work` whose ancestors other users can change makes the park items fail on the parkDir ancestor rule,
not on what they test. Keep `-Work` short: the `/TR` of a task is at most 261 characters.

Notes on individual items:
- Item 1 downloads Chromium into `<Work>\browsers1`, so the progress shows even when the browsers are already
  installed. The folder is deleted afterwards. Item 2 installs into `%LOCALAPPDATA%\ms-playwright`, where uicheck
  installs by default.
- Items 12, 23 and 64 need a symbolic link (admin or Developer Mode). They answer SKIP when `mklink` cannot make one.
- Item 35 runs only when `-Part elevated` is started from an interactive elevated console (`UserInteractive`, and a
  session id other than 0). From an ssh session it answers SKIP. There, the Task Scheduler never runs a task for the
  new account (`Last Result: 267011`), and a process started as the account exits at once.
- Item 35 creates the local account `uicaccept`, which must not already exist. It logs the account on as a batch
  job through `schtasks /RU uicaccept /RP <random password>`. The password is never written to a file, but it does
  appear on the `schtasks` command line. Afterwards the harness removes the account's rights (LSA), the account
  itself, its profile, and the shared folder `%SystemDrive%\uicwa35-*`.
- Item 71 attaches a 64 MB VHDX (`<Work>\e71.vhdx`) as a free drive letter between P and Z, then detaches and
  deletes it.

## Notes on Windows PowerShell 5.1 and the machine

- Windows PowerShell 5.1 leaves `$PSScriptRoot` empty in a `param()` default. The script computes `-Repo` (and the
  `lib` folder) after `param()`, from `$PSScriptRoot` or `$MyInvocation.MyCommand.Path`.
- The repository's `nuget.config` names a private feed. On a machine without it, a restore's NuGet audit fails the
  build with `NU1900`. The harness builds the fixture host and packs `Uicheck.Testing` with `--no-restore` when
  `obj\project.assets.json` is there, and `-LabHost` skips the build. A machine without the private feed that must
  restore sets `NuGetAudit=false` (for example `$env:NuGetAudit = 'false'` before the run, which MSBuild reads as a
  property) or restores with `-p:NuGetAudit=false` once.
- A file the host holds open (`host.log`, a journal) is read with `FileShare.ReadWrite`. `Get-Content` and
  `[IO.File]::ReadAllLines` fail on it.
- The processes of a run: the tests run inside a `dotnet.exe` (`dotnet exec ... testhost.dll` or `dotnet exec
  Parked.dll`), not in a separate test exe. The harness finds the test process by its command line, or as the
  `dotnet.exe` that started Playwright's node (`Get-Role` in `lib/common.ps1`). A `Parked.exe` or `testhost.exe`
  also counts. The browser is `chrome-headless-shell.exe`. Items 48, 49, 50, 51 and 52 sample the whole tree below
  uicheck every second (`Watch-RunTree`) and act on the first sample that holds every role they need: 48 needs
  dotnet, the test process, node and the browser; 49 and 52 need dotnet, node and the browser; 50 and 51 need dotnet.
- The warm host that a run starts is also a `uicheck.exe` below the run's `uicheck.exe` by parent id, and it has its
  own node and browser. It outlives the run by design. Items 48, 49, 50, 51 and 52 prune its tree from the run's
  tree: by `host.pid`, and by name (any `uicheck.exe` below the run) before `host.pid` is written.
- A warm host keeps the `sites.json` it started with, so it keeps the fixture port of the part that started it.
  Each part starts its fixture on a new port. So at its start, after it writes `sites.json`, and at its end, a part
  runs `uicheck --site <s> stop` for every scene site with a `host.pid`, and waits up to 30 s for `host.pid` to go.
  A host that is still up after that is killed. The `setup:hosts-start`, `setup:hosts-sites` and `setup:hosts-end`
  lines show what happened. The elevated part runs this as the user, through a task.
- Alone, `LabCheck` ends in 12-18 s, which is too short to act on. For items 47/48, 49, 50, 51 and 52 the harness adds
  the parked test `SlowCheck`, which opens the lab page and keeps it busy for 240 s, and removes it in a `finally`.
- Item 10: the state guard resets the DACL when a host starts (`PrepareWindows`), not on a command to a running host.
  So the item stops the warm host before it plants `Everyone:Read`, and reads the DACL after the ping started a new
  host.
- Item 37: the parked file inherits from `parked\pending`, which uicheck makes user-only and protected. The item
  expects that ACL, which is stricter than "parkDir's".
- Item 56: the planted error is `int x = 1` without its `;` on line 8. The item accepts `build failed: <n> error(s)`
  with n >= 1, and asserts that the first error is `parked/Syntax.cs(8,18) CS1002`.
- Item 35, and any run as another account: the task waits up to 15 minutes more than the command's own timeout,
  because the first batch logon makes the profile. A `whoami` as the account comes first (`setup:35-logon`). When no
  done file comes, the item's line names whether the runner started and what the Task Scheduler reports (Status,
  Last Run Time, Last Result, Run As User).

## What it leaves behind

It leaves nothing outside `-Work`. The exceptions are the Chromium that item 2 installs (the product's own install)
and the run's NuGet packages, which go under `<Work>\scene\state\lab\packages`.

The scene under `<Work>\scene` stays after a part. It holds the lab's state, sites.json, the park project and the
fake login of the lab site. `own` deletes and rebuilds it. After the last part, delete `-Work`.

Every host the harness starts is stopped at the end of its part, and so is the fixture host. Every junction, link,
ACL, owner, account, disk and scheduled task an item plants is undone in a `finally`, even after a failure.

## Files

- `acceptance.ps1`: the parameters, the parts and the order of the items.
- `lib/common.ps1`: results, the process runner, the ACL, link and pipe helpers, and the scheduled-task runner
  (`Invoke-AsUser`).
- `lib/scene.ps1`: the fixture host, sites.json, the login, the 7 steps, and the park project. The template is a
  port of `scripts/parked-template.sh`; the package is packed as `scripts/release.sh` packs it.
- `lib/own-state.ps1`, `lib/own-park.ps1`, `lib/elevated.ps1`, `lib/console.ps1`: the items.
- `lib/UicwaCtl.cs.txt`: the C# 5 helper that `Add-Type` compiles into `<Work>\bin\uicwa-ctl.exe`. It launches a
  program in its own console, sends Ctrl+C and Ctrl+Break, closes a console window, lists the job objects a process
  holds, and removes LSA rights.
- `Uicheck.WindowsAcceptance.Host/`: the fixture host. It starts `FixtureServer`, prints its base URL on one line,
  and runs until killed. It is not in `Uicheck.slnx`. It has the shape of a test project (xUnit v3 on
  Microsoft.Testing.Platform, a tier, coverlet) so that the repository's analyzers accept it, but it has its own
  entry point and no tests.
