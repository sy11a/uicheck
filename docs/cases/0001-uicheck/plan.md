# Case 0001 — uicheck + acuui: plan

Spec: [spec.md](spec.md). Decision: [0002](../../decisions/0002-build-design-b1-b14.md). Each slice is one PR (code
and text never share a PR). Production code: MiniMax (`code-minimax`, `code-glm` as fallback). Tests and the
fixture: a Claude-family worker. Research: GLM-5.3. Before CI, the writer runs the touched test classes and the
affected sy11a-test tiers.

## M1 — the probe on acuui (the lab check end to end)

| Slice | Content | Review |
|---|---|---|
| R1 (research) | Find the Modern UI build marker and the `/ui/wrappers` response shape in public docs. Output: a short note under `docs/research/` | the orchestrator reads it |
| S1 scaffold | Solution, .NET 10 `global.json`, `Directory.Packages.props` (B10 pins), `nuget.config` (signatures, nuget.org + the github source for analyzers), lock files, Sy11a.Analyzers, `architecture.yaml` (Core does not depend on Acuui), banned-word test, empty projects (Core, Acuui, exe, Fixture, test projects) | first review + gates |
| S2 fixture | `Uicheck.Fixture`: a port of the lab page (menu, toolbar, 30 fields, a 300-row grid, the 78 KB save, the deploy/stale switch) plus the fake `/ui/wrappers/<ScreenID>` (from R1) | first review |
| S3 output + CLI | System.CommandLine surface, output cap, spill naming, `more`, exit codes, page-text quoting (small tier) | first review |
| S4 host | Host mode, named pipe/Unix socket (owner-only), lock with stale takeover, queue and busy, `--session`, idle timeout, `stop` (browser launch and crash restart moved to S6, 2026-11-11; merged #20) | **Opus** (concurrency) |
| S5 sites + login | `sites.json`, state dirs (refused inside a git work tree), `login` (headed), login probe -> exit 3, owner-only secrets (merged #26; the probe is called before each browser command from S6 on) | **Opus** (security) |
| S6 core commands | Browser launch in the host and crash restart (from S4); the login probe before every browser command (`LoginProbe.CheckAsync`, from S5); `open`, `get`, `set`, `act`, `mark`, `find`, `tree`, `net`, `errors`, `cache`, `shot`; journal JSONL (medium tier against the fixture) | first review |
| S7 acuui | `ISiteLayer`, `map`, `View.Field` / `View[row].Field` resolution with the label fallback, wrappers cache, build marker, cache hints | first review |
| S8 delivery | `SKILL.md` (+ acuui section), `skill install`, `install-browsers`, release publish (win-x64 zip + SHA-256) | first review |

**M1 exit:** on the fixture, through the acuui path, the lab's 7-step check passes with about 300 chars of answers
or fewer (medium tier, Linux). The large tier (host and named pipe) passes on the Windows test VM. A tagged release
zip exists.

## M2 — park and visual

- `Uicheck.Testing` (helpers for parked tests), its .nupkg in the release.
- `park` (pending/ -> accepted by the operator), `[Category(ScreenID)]`, aria snapshot and Verify.Playwright
  assertions for marked steps; Verify.Playwright pinned and its signer trusted.
- `diff-shot <a> <b>` (a number), `cache clear` (browser side only).

**M2 exit:** a journal of the 7-step check parks into a test that passes on the fixture, and fails on a stale
bundle and on a broken save.

## M3 — runs by screen

- `uicheck run --screens A,B`: stale check, then `dotnet test --filter Category=...` in `parkDir`, one line per
  test, a trace zip on failure.
- The acutools side (code change -> screens) is filed in acutools on the operator's word.

## Dependencies

R1 -> S2 (fake wrappers) and S7. S1 -> everything. S3 -> S4 -> S5, S6 -> S7 -> S8. The census may reshape S6/S7
before they start.
