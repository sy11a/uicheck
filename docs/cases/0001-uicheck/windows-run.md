# Windows run - the checklist

**Status (2026-11-14):** run on the local VM (`promto-twin`, Windows 11 Pro, as a non-elevated user) by the test suite
(3861 tests, 0 failed, #77) and by the acceptance harness `tests/Uicheck.WindowsAcceptance/` for the items the suite
does not cover (final round: own 37 PASS, elevated 9 PASS + 1 SKIP, console 6 PASS). Item 35 is NOT yet checked
(see there), nor the second Ctrl+C of item 50 (the harness could not deliver it: the console was already closing). Fixes the run found: #77 (the volume-root rule, the ancestor in the line, the host spawn's handles, local
paths), #78 (`.JSONL` on Windows, the run's copy deleted). Rerun: `tests/Uicheck.WindowsAcceptance/README.md`.

Run these from a normal (not elevated) console unless an item says otherwise, and note each result: OK, or the line
you saw. Items marked (inferred) are read from the code, not certain. The file:line under each item names the code it
exercises (paths under `src/`). The tag `v0.1.0` waits until this run passes (decision 0002, "Rulings").

A running host keeps the site profile it started with: after editing `sites.json`, run `uicheck --site <s> stop`
(or wait for the idle exit) before the change takes effect.

Before you start:
- Sites live in `%APPDATA%\uicheck\sites.json`, state in `%LOCALAPPDATA%\uicheck\<site>\`; `UICHECK_CONFIG_DIR` and
  `UICHECK_STATE_DIR` (a ROOT: `<root>\<site>`) override them.
- Exit codes: 0 ok, 1 check false, 2 usage, 3 unavailable, 4 timeout/busy/stopped.
- `login` and `ping` read `sites.json` first: the state-directory checks below need a valid site profile.

Changed by #75 (2026-11-14), so expect it:
- **Run from a normal prompt.** An elevated prompt is refused, as root is on Linux: `refusing to run as root or
  elevated: <path>` (items 15-16). A state folder made from an elevated prompt BEFORE #75 is owned by Administrators
  and is now refused from a normal prompt (`state directory does not belong to the current user: <path>`); take it
  back with `takeown /f %LOCALAPPDATA%\uicheck\<site> /r` or delete it and run `login` again.
- **parkDir is checked as on Linux,** through its DACL: owned by you, and no account but you, SYSTEM and
  Administrators may write, delete, or change its permissions or owner (items 45, 69-73). A park on a second NTFS
  drive is refused until that drive's root is tightened: a non-system volume's root grants Authenticated Users
  Modify, which includes delete.

## install-browsers

1. `uicheck install-browsers 1>out.txt 2>err.txt` -> `out.txt` holds only `browsers installed: chromium`; the
   progress is in `err.txt`. (`Uicheck/InstallBrowsersCommand.cs:93,104-128`)
2. After it, `%LOCALAPPDATA%\ms-playwright` holds Chromium (inferred). (`Uicheck.Core/Run/RunEnvironment.cs:252`)
3. `set node_options=--x` (lower case), then install -> `browser install refused: unset ...` exit 2 (names compare
   case-insensitively). (`Uicheck.Core/Browser/BrowserInstall.cs:120,264,290`)
4. `set PLAYWRIGHT_BROWSERS_PATH=rel\dir`, then install -> `browsers path must be a full path` exit 2.
   (`BrowserInstall.cs:47,218`)
5. `uicheck install-browsers --download-host http://x` -> `bad download host: use --download-host https://<host>`
   exit 2. (`BrowserInstall.cs:40,223`)

## login and the state directory

6. `uicheck login <site>` -> a headed browser; after sign-in `login saved: <site>`. (`Uicheck.Core/Sites/SiteLogin.cs:204`)
7. `icacls %LOCALAPPDATA%\uicheck\<site>` -> one entry, your user `(OI)(CI)(F)`, nothing inherited (no `(I)`).
   (`Uicheck.Core/Host/StateDirectoryGuard.cs:127-173,199-215`)
8. `icacls %LOCALAPPDATA%\uicheck\<site>\storage-state.json` -> only your user `(F)`, nothing inherited; no
   `storage-state.json.new-*` left. (`Uicheck.Core/Sites/StorageState.cs:55-60,141-180`)
9. `uicheck login <site> --check` -> `login ok: <site>`. (`SiteLogin.cs:107`)
10. Add Everyone:Read to the site folder (Security tab), `uicheck --site <site> stop`, then `ping` -> works, and the
    folder's DACL is back to your user only: the DACL is reset when a host STARTS, not on a command to a running host.
    (`StateDirectoryGuard.cs:141-152`)
11. Replace the site folder with a junction (`mklink /J %LOCALAPPDATA%\uicheck\<site> C:\other`), then `ping` ->
    `state directory is a symbolic link: <path>` exit 3; `C:\other`'s DACL unchanged.
    (`StateDirectoryGuard.cs:131-134`, `Uicheck.Core/Host/StateDirectoryCheck.cs:68`)
12. The same with `mklink /D` (admin or Developer Mode) -> the same line.
13. As admin, make a folder owned by another user whose DACL your user cannot change; point `UICHECK_STATE_DIR` at its
    parent; `ping` -> `state directory is not owner-only: <path>` exit 3. (`StateDirectoryGuard.cs:144-152`)
14. A folder whose DACL you may change but owned by another user (`icacls <dir> /setowner <other>` as admin) ->
    `state directory does not belong to the current user: <path>` exit 3. (`StateDirectoryGuard.cs:163-166,175-194`)
15. In an elevated prompt, `uicheck --site <site> ping` -> `refusing to run as root or elevated: <path>`, and nothing
    is created. (`Uicheck.Core/Host/StateDirectoryGuard.cs`, `PrepareWindows`)
16. A state folder owned by Administrators (made elevated before #75) from a normal prompt -> `state directory does
    not belong to the current user: <path>`; after `takeown /f <folder> /r` -> works.
17. `set UICHECK_STATE_DIR=C:\somerepo\state` where `C:\somerepo` has a `.git`; `ping` -> `state directory is inside a
    git work tree: <path>` exit 2. (`StateDirectoryGuard.cs:76-79`, `StateDirectoryCheck.cs:76`)
18. A `storage-state.json` directly in the `UICHECK_STATE_DIR` root; `ping` -> `UICHECK_STATE_DIR is now a root: move
    <root>\storage-state.json into <root>\<site>\`. (`StateDirectoryGuard.cs:85-88`, `StateDirectoryCheck.cs:78`)
19. `uicheck --site con ping`, and `--site NUL.x`, `--site com1`, `--site lpt9` -> `bad site name: con` (etc.) exit 2.
    (`Uicheck.Core/Sites/SiteName.cs:59-71`, `Uicheck/Program.cs:124-139`)
20. `uicheck login con` -> `bad site name: con` on stderr, exit 2. (`Uicheck/LoginCommand.cs:97-100`)
21. `uicheck --site demo. ping` -> `bad site name: demo.` exit 2. (`SiteName.cs:48-51`)
22. `uicheck --site Prod ping`, then `uicheck --site prod ping` -> one folder `%LOCALAPPDATA%\uicheck\prod` and the same
    `host pid=` in both answers. (`Uicheck.Core/Sites/SitePaths.cs:199`, `Uicheck.Core/Host/HostPaths.cs:61`)
23. Replace `storage-state.json` with a file symlink (`mklink`), then a command that uses the login -> `storage state is
    not owner-only: <path>` (where it prints: inferred). (`StorageState.cs:111-115`, `Uicheck.Core/Sites/StorageStateUse.cs:48`)
24. Without `sites.json`: `uicheck login x` -> `no sites.json: %APPDATA%\uicheck\sites.json`. (`LoginCommand.cs:194`)

## the host and its named pipe

25. `uicheck --site demo ping` -> `host pid=<n> up=<s>s sessions=<k>`; no console window appears for the host.
    (`Uicheck.Core/Host/PingCommand.cs:22`, `Uicheck/HostClient.cs:359-377`)
26. PowerShell: `[IO.Directory]::GetFiles('\\.\pipe\') | sls uicheck-` -> one pipe `uicheck-<16 hex>` per state folder.
    (`HostPaths.cs:37,61,149-153`)
27. The same `UICHECK_STATE_DIR` spelled in another case (`C:\USERS\...`); `ping` -> the same pid and pipe.
    (`HostPaths.cs:59-61`)
28. A state path longer than 107 bytes -> no `path too long for the host socket` refusal (Unix only).
    (`HostPaths.cs:158-159`)
29. `%LOCALAPPDATA%\uicheck\demo\host.log` -> `<utc> host note: the host stays in the session of the terminal`.
    (`Uicheck/Program.cs:490-496,540-545,613-615`)
30. With a warm host, Ctrl+C or Ctrl+Break in the console that started it, then `ping` -> the same pid.
    (`Program.cs:444,465,525-534`)
31. Close the console that started the host; `ping` from a new console -> the same pid (inferred).
    (`HostClient.cs:359-377`)
32. `uicheck --site demo stop` -> `stopped`, returns once `host.pid` is gone; `stop` again -> `no host` exit 0.
    (`Uicheck.Core/Host/StopCommand.cs:17`, `HostClient.cs:89-94,230-247`, `Program.cs:426-430`)
33. `uicheck host --site demo` (the hidden foreground host), then Ctrl+C -> it leaves, the lock is freed; a second one
    while one runs -> `host already running (pid <n>)`. (`Uicheck.Core/Host/HostServer.cs:184-190`)
34. Kill the host in Task Manager; `ping` -> a new pid. (`HostClient.cs:251-260`)
35. Another Windows user (`runas`) with the same `UICHECK_STATE_DIR` -> a state-directory refusal (13/14) or `host
    unavailable` exit 3, never the first user's answer (inferred; pipes are `CurrentUserOnly`). NOT YET CHECKED: on the
    VM, from a non-interactive (ssh) session, Task Scheduler never runs a task for the second account (Last Result
    267011) and a process started for it with `Start-Process -Credential` exits at once; run the harness's elevated
    part from an interactive elevated console to check it.
    (`Uicheck.Core/Host/HostChannel.cs:176-183`, `HostClient.cs:297-315`)
36. `%LOCALAPPDATA%\uicheck\<site>\journal\default.jsonl` -> one JSON line per command; its ACL is the folder's,
    user-only (inferred). (`Uicheck.Core/Host/HostJournal.cs:114,137-141`)

## park

37. `uicheck --site <s> park default --name SaveCheck` -> `parked <path> steps=<n> asserts=<k>`; the file is in
    `<parkDir>\parked\pending\`, inheriting the user-only, protected ACL uicheck gives `parked\pending` (stricter than
    parkDir's own). (`Uicheck.Core/Park/ParkCommand.cs:111`, `Uicheck.Core/Park/ParkFile.cs:28`)
38. Park the same name again -> the existing file is not overwritten (note the line you see). (`ParkFile.cs:20-48`)
39. `park <full path in another case>\JOURNAL\default.jsonl --name X` -> accepted. (`Uicheck/ParkCommand.cs:135-145`)
40. `park default --name Con` (also `Nul`, `Com1`, `Lpt9`) -> `bad name: use PascalCase letters and digits` exit 2.
    (`Uicheck.Core/Park/ParkName.cs:12,18-23,55`)
41. parkDir inside a git repository with a remote -> `parkDir refused: repository has a remote: <path>` exit 2.
    (`Uicheck.Core/Park/ParkDirGuard.cs:28,555`)
42. parkDir a junction or symlink, or under one -> `parkDir refused: is a symbolic link: <path>`.
    (`ParkFile.cs:56-73`, `ParkDirGuard.cs:220`)
43. `parked` a junction -> `parkDir refused: parked is a symbolic link: <path>`. (`ParkDirGuard.cs:19`)
44. parkDir = the state folder in another case -> `parkDir refused: overlaps the state directory: <path>`.
    (`ParkDirGuard.cs:18,433-450`)
45. parkDir owned by another user, or writable by Everyone -> refused (`parkDir refused: ...`, the same lines as on
    Linux). (`Uicheck.Core/Park/ParkDirGuard.cs`, `Uicheck.Core/Sites/WindowsDacl.cs`)
46. `park ... --assert-shot <n>` -> `<Name>.step<n>.verified.png` beside the test. (`Uicheck.Core/Park/ParkBaseline.cs:59-66`)

## run

47. `uicheck --site <s> run --all` -> `<n> tests: <p> passed <f> failed <s> skipped screens=<k> fresh=... <t>s: ...`;
    needs `dotnet.exe` on PATH or `DOTNET_HOST_PATH`. (`Uicheck.Core/Run/RunAnswer.cs:295-360`, `Uicheck.Core/Run/DotnetLocator.cs:42-61`)
48. Process Explorer during a run -> dotnet, testhost, node and chrome in one job; if the job cannot be assigned:
    `run refused: the child could not be bound to the run` exit 3. (`Uicheck/WindowsJob.cs:25-60`, `Uicheck/DotnetProcess.cs:110-120`)
49. During a run, end only `uicheck.exe` in Task Manager -> testhost, node and chrome vanish at once; a new run is not
    `busy: an earlier run's tests are still running ...`. (`WindowsJob.cs:6-19`, `Uicheck.Core/Run/RunLock.cs:197`)
50. Ctrl+C during the build or the tests -> `stopped: run after <s>s, <d> of <t> tests done; killed` exit 4, printed
    after the cleanup; a second Ctrl+C does not cut the cleanup short. (`Uicheck/RunCommand.cs:22-23,87-150`)
51. Ctrl+Break during a run -> the same `stopped:` line (inferred). (`RunCommand.cs:23`)
52. Close the console window during a run -> the children die with the job; `runs\<id>` may stay until the next sweep
    (inferred). (`WindowsJob.cs:6-12`, `DotnetProcess.cs:114-116`)
53. A second `run` while one runs -> `busy: run since HH:mm:ss` exit 4. (`RunLock.cs:38-39,190-198`)
54. dotnet off PATH, or `dotnet.exe` only in parkDir or the current directory -> `no dotnet` exit 2.
    (`DotnetLocator.cs:48,219`)
55. In the parkDir's `nuget.config`, a source `C:\feed` -> `test project refused: nuget.config: source not relative`
    exit 2; `\\server\share` -> `... source not allowed`; `..\x` -> `... source outside parkDir`; the local feed in
    another case -> accepted. (`Uicheck.Core/Run/NuGetConfigAllowList.cs:306-375`)
56. A syntax error in an accepted `parked\X.cs` -> `build failed: 1 error, first parked/X.cs(<l>,<c>) CS<code>; log
    <path>` exit 3. (`Uicheck.Core/Run/BuildErrors.cs:136-146`)
57. A test that prints its environment -> `USERPROFILE`, `HOME`, `DOTNET_CLI_HOME` are the run's private `home`;
    `TEMP`/`TMP` the run's `tmp`; `SystemRoot`, `windir`, `ProgramFiles` kept. (`RunEnvironment.cs:62-80,163-215`)
58. After the run, `%LOCALAPPDATA%\uicheck\<s>\runs\<id>\` holds no copy and no home; at most 5 runs kept.
    (`Uicheck.Core/Run/RunDirectory.cs:343-348`, `Uicheck.Core/Run/ParkProjectCopy.cs:339-342`)
59. `uicheck --site <s> run --all --allow-stale < nul` -> `--allow-stale needs a terminal` exit 2. (`RunCommand.cs:265-268`)

## skill install

60. `uicheck skill install --claude` -> `skill installed: %USERPROFILE%\.claude\skills\uicheck\SKILL.md (<n> chars,
    uicheck <v>)`; with `CLAUDE_CONFIG_DIR` set, under it. (`Uicheck.Core/Skill/SkillInstall.cs:59-81,188-192`)
61. `uicheck skill install --opencode` -> `%USERPROFILE%\.config\opencode\skills\uicheck\SKILL.md`; again -> `skill up
    to date: <path>`.
62. SKILL.md without `name: uicheck`, or empty -> `skill not ours: <path> (use --force)` exit 2; `--force` replaces it.
    (`SkillInstall.cs:106,252-262`)
63. The target a directory -> `skill target is no regular file: <path>` exit 2. (`SkillInstall.cs:250-255`)
64. The target a symlink, no `--force` -> `skill not ours: <path> (use --force)`. (`SkillInstall.cs:181-185`)
65. The target read-only, then `--force` -> (inferred) `skill install failed: <path>` exit 3. (`SkillInstall.cs:194-197`)

## shots and traces

66. `uicheck shot <addr>` -> `<path> <w>x<h> tokens=<n>`; the PNG's ACL is the state folder's (inferred).
    (`Uicheck.Core/Browser/ShotCommand.cs:85-88,106-110`)
67. A parked test that fails during `run` -> `FAIL ... trace=<state>\runs\<id>\traces\<Name>.<Name>Async.zip`.
    (`Uicheck.Testing/ParkedTrace.cs:196-237,324-363`)
68. `UICHECK_TRACE_DIR` outside `<state>\runs\<id>\traces` (a test run outside `run`) -> the test fails with `trace dir
    refused`. (`ParkedTrace.cs:34,170-173`)

## Added by #75 (the Windows DACL checks)

69. A park under your profile (`%USERPROFILE%\parks\x`, stock permissions) -> `park` works.
70. Give Everyone Modify on the parkDir (Security tab), then `park` -> refused (`parkDir refused: ...`); remove it ->
    works.
71. A park on a second NTFS drive (`D:\parks\x`) with the drive root's stock permissions -> refused (a parent others
    can change); remove Authenticated Users' Modify from `D:\` (keep it on the folders that need it) -> works.
72. Give Everyone write on one file of the park project (e.g. `parked\X.cs`), then `run` -> `test project refused:
    ... writable` (the line as on Linux); a file owned by another account (`icacls <file> /setowner <other>` as admin)
    -> refused as not owned.
73. Replace `storage-state.json` with a file another account owns or can write (copy one made by another user), then
    a command that uses the login -> `storage state is not owner-only: <path>`.
