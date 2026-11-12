#!/usr/bin/env bash
# The check of a release zip (decision 0002 B11), on Linux, with no Windows machine:
#
#   scripts/verify-release.sh <dir>/uicheck-<x.y.z>[-dirty]-win-x64.zip
#
# 1. the hash: <zip>.sha256 is exactly one line naming exactly the zip, and `sha256sum
#    -c` of it passes in the folder of the zip. A missing or failed hash stops the script
#    at once (exit 1): nothing of that zip is listed, unpacked or run. So does an entry
#    with a `..` segment, an absolute path or a symlink, before anything is unpacked;
# 2. the required entries are in the zip, among them the Windows node of the
#    Playwright driver (.playwright/node/win32_x64/node.exe) and its licence notice
#    (.playwright/node/LICENSE);
# 3. the forbidden entries are not: symbols (*.pdb), documentation files (*.xml),
#    browsers (chrome*, ms-playwright), sites.json, state and any driver node other
#    than .playwright/node/win32_x64;
# 4. uicheck.runtimeconfig.json is framework-dependent: Microsoft.NETCore.App 10.x and
#    no includedFrameworks;
# 5. the managed entry runs here: `dotnet uicheck.dll --version` prints the version (the
#    informational version, x.y.z or x.y.z+<suffix>), and `skill install --claude --dir
#    <scratch>` exits 0 with a file whose last line is `uicheck <that version>`.
#
# Not covered on Linux: uicheck.exe itself, the named pipe and install-browsers on
# Windows.
#
# After the hash and the entry safety, every check runs; each failed check prints one
# line. The exit code is 0 only when every check passed.

set -euo pipefail

die() {
  printf 'verify-release: %s\n' "$1" >&2
  exit 1
}

failures=0
fail() {
  printf 'verify-release: FAIL %s\n' "$1"
  failures=$((failures + 1))
}

if (( $# != 1 )); then
  die "usage: scripts/verify-release.sh <uicheck-x.y.z[-dirty]-win-x64.zip>"
fi

for tool in dotnet unzip sha256sum jq mktemp; do
  command -v "$tool" > /dev/null || die "$tool is not on the PATH"
done

zip_path="$1"
if [[ ! -f "$zip_path" ]]; then
  die "no such zip: $zip_path"
fi
zip_dir="$(cd -- "$(dirname -- "$zip_path")" && pwd)"
zip_name="$(basename -- "$zip_path")"
zip_abs="$zip_dir/$zip_name"

if [[ ! "$zip_name" =~ ^uicheck-([0-9]+\.[0-9]+\.[0-9]+)(-dirty)?-win-x64\.zip$ ]]; then
  die "the zip name is not uicheck-<x.y.z>[-dirty]-win-x64.zip: $zip_name"
fi
version="${BASH_REMATCH[1]}"

# Stops at once: the zip is not trusted, so nothing more of it is listed, unpacked or run.
stop() {
  printf 'verify-release: %d check(s) failed\n' "$failures"
  exit 1
}

# 1. The hash, before anything else: nothing from a zip whose hash did not match is ever
#    unpacked or run. The .sha256 is exactly one line naming exactly this zip.
if [[ ! -f "$zip_abs.sha256" ]]; then
  fail "hash: $zip_name.sha256 is missing"
  stop
fi
hash_lines=()
mapfile -t hash_lines < "$zip_abs.sha256"
if (( ${#hash_lines[@]} != 1 )) || [[ ! "${hash_lines[0]}" =~ ^[0-9a-f]{64}\ \ (.*)$ ]] ||
  [[ "${BASH_REMATCH[1]}" != "$zip_name" ]]; then
  fail "hash: $zip_name.sha256 is not exactly one line '<sha256>  $zip_name'"
  stop
fi
if ! (cd -- "$zip_dir" && sha256sum --status -c -- "$zip_name.sha256"); then
  fail "hash: $zip_name does not match $zip_name.sha256"
  stop
fi

# The scratch folder: beside the zip, never /tmp. It goes away on exit.
scratch="$(mktemp -d -- "$zip_dir/verify.XXXXXX")" || die "cannot create a scratch folder"
trap 'rm -rf -- "$scratch"' EXIT

# The listing. A zip that unzip cannot read fails here and stops the checks of the
# content: they would only repeat the same failure.
listing=""
if ! listing="$(unzip -Z1 -- "$zip_abs" 2>/dev/null)" || ! unzip -tqq -- "$zip_abs" > /dev/null 2>&1; then
  fail "zip: $zip_name cannot be read"
  stop
fi

# No entry may leave the folder it is unpacked to: no `..` segment, no absolute path
# (also a drive or a backslash), no symlink entry (`unzip -Z` shows the type as `l`).
# Any of them stops before `unzip -d`.
escaping="$(grep -E '(^|[/\\])\.\.([/\\]|$)|^[/\\]|^[A-Za-z]:' <<< "$listing" || true)"
if [[ -n "$escaping" ]]; then
  fail "zip: entries leave the folder: $(tr '\n' ' ' <<< "$escaping")"
  stop
fi
details=""
if ! details="$(unzip -Z -- "$zip_abs" 2>/dev/null)"; then
  fail "zip: $zip_name cannot be read"
  stop
fi
if grep -qE '^l' <<< "$details"; then
  fail "zip: symlink entries: $(grep -E '^l' <<< "$details" | tr '\n' ' ')"
  stop
fi

# 2. The required entries.
required=(
  uicheck.exe
  uicheck.dll
  Uicheck.Core.dll
  Uicheck.Acuui.dll
  Microsoft.Playwright.dll
  System.CommandLine.dll
  Microsoft.Bcl.AsyncInterfaces.dll
  uicheck.deps.json
  uicheck.runtimeconfig.json
  playwright.ps1
  .playwright/package/package.json
  .playwright/package/cli.js
  .playwright/node/win32_x64/node.exe
  .playwright/node/LICENSE
)
for entry in "${required[@]}"; do
  if ! grep -qxF -- "$entry" <<< "$listing"; then
    fail "entry missing: $entry"
  fi
done

# 3. The forbidden entries: matched on every path segment, case-insensitively.
forbidden="$(grep -iE '(^|/)([^/]*\.pdb|[^/]*\.xml|chrome[^/]*|ms-playwright|sites\.json|state)(/|$)' <<< "$listing" || true)"
if [[ -n "$forbidden" ]]; then
  fail "forbidden entries: $(tr '\n' ' ' <<< "$forbidden")"
fi
other_nodes="$(grep -E '^\.playwright/node/[^/]+/' <<< "$listing" | grep -vE '^\.playwright/node/win32_x64/' || true)"
if [[ -n "$other_nodes" ]]; then
  fail "driver: a node other than win32_x64: $(tr '\n' ' ' <<< "$other_nodes")"
fi

# 4. Framework-dependent on .NET 10.
unpacked="$scratch/uicheck"
if ! unzip -qq -- "$zip_abs" -d "$unpacked" 2>/dev/null; then
  fail "zip: $zip_name cannot be unpacked"
else
  runtimeconfig="$unpacked/uicheck.runtimeconfig.json"
  if [[ ! -f "$runtimeconfig" ]] ||
    ! jq -e '.runtimeOptions
             | (has("includedFrameworks") | not)
               and ([.framework // empty, (.frameworks // [])[]]
                    | any(.name == "Microsoft.NETCore.App" and (.version | startswith("10."))))' \
      "$runtimeconfig" > /dev/null 2>&1; then
    fail "runtimeconfig: not framework-dependent on Microsoft.NETCore.App 10.x"
  fi

  # 5. The managed entry runs here.
  printed=""
  if ! printed="$(dotnet "$unpacked/uicheck.dll" --version 2>/dev/null)"; then
    fail "run: dotnet uicheck.dll --version failed"
  elif [[ "$printed" != "$version" && "$printed" != "$version+"* ]]; then
    fail "run: --version printed '$printed', expected $version or $version+<suffix>"
  fi

  skill_dir="$scratch/skill"
  mkdir -p -- "$skill_dir"
  if ! dotnet "$unpacked/uicheck.dll" skill install --claude --dir "$skill_dir" > /dev/null 2>&1; then
    fail "run: skill install --claude --dir <scratch> did not exit 0"
  else
    skill_file="$(find "$skill_dir" -type f -name 'SKILL.md' | head -n 1)"
    last_line=""
    if [[ -n "$skill_file" ]]; then
      last_line="$(tail -n 1 -- "$skill_file")"
    fi
    if [[ -z "$skill_file" ]]; then
      fail "run: skill install wrote no SKILL.md"
    elif [[ "$last_line" != "uicheck $printed" ]]; then
      fail "run: the skill ends '$last_line', expected 'uicheck $printed'"
    fi
  fi
fi

if (( failures == 0 )); then
  printf 'verify-release: OK %s (%s entries)\n' "$zip_name" "$(wc -l <<< "$listing" | tr -d ' ')"
  exit 0
fi
printf 'verify-release: %d check(s) failed\n' "$failures"
exit 1
