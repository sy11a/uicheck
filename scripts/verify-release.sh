#!/usr/bin/env bash
# The check of a release (decision 0002 B11), on Linux, with no Windows machine:
#
#   scripts/verify-release.sh <dir>/uicheck-<x.y.z>[-dirty].sha256
#
# Nothing of a release is signed: the hash file is the anchor, and the checks after it catch a
# wrongly built release. The hash file proves that the bytes are whole, not where they come
# from: whoever can replace the zip beside it can replace the hash file too. Decision 0002 B11
# leaves signing out, and no second channel publishes the hash: compare the hash file with the
# one release.sh printed on the machine that built it. The expected template files and pins come from the checkout that runs
# this script (scripts/parked-template.sh and Directory.Packages.props), not from the release:
# after a pin bump an older release fails here. Verify a release with the commit it was built
# from (release.sh prints it).
#
# 1. the hash: the hash file is exactly two lines, `<sha256>  uicheck-<v>-win-x64.zip` then
#    `<sha256>  Uicheck.Testing.<v>.nupkg` (<v> as in the name of the hash file); the zip and
#    the package are copied into the scratch folder first (owner-only, under artifacts/ of
#    this checkout, never inside the release folder), and the SHA-256 of each copy is the
#    one of its line (compared directly, no `sha256sum -c`). From then on only the copies are
#    listed, unpacked and run: no swap of a file of the release between the hash and its use
#    reaches the checks. A malformed or failed hash file stops the
#    script at once (exit 1): nothing of the release is listed, unpacked or run. So does an
#    entry of the zip or of the package with a `..` segment, an absolute path, a drive, a
#    backslash, a name Windows changes (< > : | " * ? anywhere, or a path segment that ends in
#    a dot or a space), a name that another entry repeats (case-folded) or a symlink (the type column
#    `l` of `unzip -Z`), and an archive that unpacks to more than 1 GiB, before anything is
#    unpacked; and any symlink that `find <unpacked> -type l` prints after the zip is unpacked,
#    before `dotnet` runs. The folder of the release and the checkout must not hold [ ] * ? or
#    \ in their paths (unzip reads the archive path as a pattern); UNZIP, UNZIPOPT, ZIPINFO and ZIPINFOOPT are
#    unset;
# 2. the zip:
#    - the required entries are in it, among them the Windows node of the Playwright driver
#      (.playwright/node/win32_x64/node.exe), its licence notice (.playwright/node/LICENSE)
#      and parked-template/ (any case): exactly Parked.csproj, Directory.Build.props,
#      Directory.Build.targets, Directory.Packages.props and nuget.config;
#    - every entry is on the allow-list: the top-level files of the required entries (no
#      other top-level file), .playwright/package/**, .playwright/node/win32_x64/**,
#      .playwright/node/LICENSE and parked-template/ (checked on its own, below); and no entry
#      is on the deny-list, matched on every path segment, case-insensitively: symbols
#      (*.pdb), documentation files (*.xml), browsers (chrome*, ms-playwright), sites.json,
#      state, and the test side (nunit*.dll, Uicheck.Testing.dll,
#      Microsoft.Playwright.NUnit.dll, Microsoft.Playwright.TestAdapter.dll, Verify*). Both
#      give one line, `zip: forbidden entries: ...`;
#    - parked-template/: each of the five files is byte for byte the file that
#      scripts/parked-template.sh <v> writes from this checkout (the rules uicheck run checks
#      before it builds a parkDir are the rules of that one generation);
#    - uicheck.runtimeconfig.json is framework-dependent: Microsoft.NETCore.App 10.x and no
#      includedFrameworks;
#    - only when every check before it passed, the managed entry runs here: `dotnet
#      uicheck.dll --version` prints the version (the informational version, x.y.z or
#      x.y.z+<suffix>), and `skill install --claude --dir <scratch>` exits 0 with a file whose
#      last line is `uicheck <that version>`;
# 3. the package:
#    - its entries are exactly the parts of a package (the nuspec, [Content_Types].xml,
#      _rels/.rels, the core properties) and lib/net10.0/ Uicheck.Testing.dll,
#      Uicheck.Core.dll and Uicheck.Acuui.dll, each of them present, and the documentation
#      file of Uicheck.Testing (lib/net10.0/Uicheck.Testing.xml, for the editor) at most:
#      no symbols, no other DLL;
#    - its Uicheck.Core.dll and Uicheck.Acuui.dll have the SHA-256 of those of the zip;
#    - the nuspec holds no comment, DTD, CDATA section or entity (<!--, <!DOCTYPE, <![CDATA[,
#      &), names Uicheck.Testing at <v> and declares, for net10.0 alone, exactly
#      Microsoft.Playwright, Microsoft.Playwright.NUnit and NUnit at their exact pins of
#      Directory.Packages.props: no Verify* package, no Uicheck.* package.
#
# Not covered on Linux: uicheck.exe itself, the named pipe and install-browsers on
# Windows.
#
# After the hash and the entry safety, every check runs; each failed check prints one
# line (text of the release in it: printable characters only). The exit code is 0 only when
# every check passed.

set -euo pipefail

repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"

# unzip and zipinfo read options from these.
unset UNZIP UNZIPOPT ZIPINFO ZIPINFOOPT

die() {
  printf 'verify-release: %s\n' "$1" >&2
  exit 1
}

failures=0
fail() {
  printf 'verify-release: FAIL %s\n' "$1"
  failures=$((failures + 1))
}

# Text of the release on one line, printable characters only (no escape sequences reach the
# terminal); the line ends become $1 (a space by default).
printable() {
  tr '\n' "${1:- }" | tr -cd '[:print:]'
}

if (( $# != 1 )); then
  die "usage: scripts/verify-release.sh <dir>/uicheck-<x.y.z>[-dirty].sha256"
fi

for tool in dotnet unzip sha256sum jq mktemp sed grep tr sort uniq find cmp sh cp; do
  command -v "$tool" > /dev/null || die "$tool is not on the PATH"
done

hash_path="$1"
if [[ ! -f "$hash_path" ]]; then
  die "no such hash file: $hash_path"
fi
release_dir="$(cd -- "$(dirname -- "$hash_path")" && pwd)"
hash_name="$(basename -- "$hash_path")"

case "$release_dir" in
  *'['* | *']'* | *'*'* | *'?'* | *'\'*)
    die "the release folder path holds [ ] * ? or \\ (unzip reads them as a pattern): $release_dir"
    ;;
esac

if [[ ! "$hash_name" =~ ^uicheck-(([0-9]+\.[0-9]+\.[0-9]+)(-dirty)?)\.sha256$ ]]; then
  die "the hash file name is not uicheck-<x.y.z>[-dirty].sha256: $hash_name"
fi
package_version="${BASH_REMATCH[1]}"
version="${BASH_REMATCH[2]}"
zip_name="uicheck-$package_version-win-x64.zip"
nupkg_name="Uicheck.Testing.$package_version.nupkg"
zip_abs="$release_dir/$zip_name"
nupkg_abs="$release_dir/$nupkg_name"

# Stops at once: the release is not trusted, so nothing more of it is listed, unpacked or
# run.
stop() {
  printf 'verify-release: %d check(s) failed\n' "$failures"
  exit 1
}

# 1. The hash, before anything else: nothing from a file whose hash did not match is ever
#    listed, unpacked or run. The hash file is exactly two lines naming exactly the zip and
#    the package, in that order.
hash_lines=()
mapfile -t hash_lines < "$hash_path"
hash_line_ok() {
  [[ "$1" =~ ^[0-9a-f]{64}\ \ (.*)$ ]] && [[ "${BASH_REMATCH[1]}" == "$2" ]]
}
if (( ${#hash_lines[@]} != 2 )) ||
  ! hash_line_ok "${hash_lines[0]}" "$zip_name" ||
  ! hash_line_ok "${hash_lines[1]}" "$nupkg_name"; then
  fail "hash: $hash_name is not exactly the two lines '<sha256>  $zip_name' and '<sha256>  $nupkg_name'"
  stop
fi

# The scratch folder: under artifacts/ of the checkout that runs this script, never /tmp and
# never inside the release folder (another user who can write there could rename it after the
# hash and put a folder of their own at its path). mktemp -d makes it owner-only (0700). It
# goes away on exit. The zip and the package are copied into it, the copies are hashed, and
# from here on only the copies are read: a file of the release swapped after the hash never
# reaches a check.
scratch_root="$repo_root/artifacts"
case "$scratch_root" in
  *'['* | *']'* | *'*'* | *'?'* | *'\'*)
    die "the checkout path holds [ ] * ? or \\ (unzip reads them as a pattern): $repo_root"
    ;;
esac
if [[ -L "$scratch_root" ]]; then
  die "$scratch_root is a symlink"
fi
mkdir -p -- "$scratch_root" || die "cannot create $scratch_root"
if [[ -L "$scratch_root" || ! -d "$scratch_root" ]]; then
  die "$scratch_root is not a folder of the checkout"
fi
scratch="$(mktemp -d -- "$scratch_root/verify.XXXXXX")" || die "cannot create a scratch folder"
trap 'rm -rf -- "$scratch"' EXIT
zip_copy="$scratch/$zip_name"
nupkg_copy="$scratch/$nupkg_name"

# The SHA-256 of a file, the 64 hex digits alone; empty when the file cannot be read.
digest_of() {
  local printed
  printed="$(sha256sum < "$1" 2>/dev/null)" || return 0
  printf '%s' "${printed%% *}"
}
zip_digest=""
nupkg_digest=""
if cp -- "$zip_abs" "$zip_copy" 2>/dev/null && cp -- "$nupkg_abs" "$nupkg_copy" 2>/dev/null; then
  zip_digest="$(digest_of "$zip_copy")"
  nupkg_digest="$(digest_of "$nupkg_copy")"
fi
if [[ "$zip_digest" != "${hash_lines[0]:0:64}" || "$nupkg_digest" != "${hash_lines[1]:0:64}" ]]; then
  fail "hash: $zip_name or $nupkg_name does not match $hash_name"
  stop
fi

# The listing of an archive, and the safety of its entries, before `unzip -t` and `unzip -d`:
# no entry may leave the folder it is unpacked to (no backslash anywhere, no `..` segment, no
# absolute path, no drive), no name is repeated (case-folded: unzip -p concatenates the
# repeats, and NuGet and Windows see one), no entry is a symlink (`unzip -Z` shows the type
# as `l`), and the archive unpacks to at most 1 GiB (the total line of `unzip -Z`). An
# archive that unzip cannot read, or any of those entries, stops.
size_ceiling=$((1024 * 1024 * 1024))
listing=""
list_safely() {
  local archive="$1"
  local name
  local details=""
  local bad
  local total
  name="$(basename -- "$archive")"
  listing=""
  if ! listing="$(unzip -Z1 -- "$archive" 2>/dev/null)" || ! details="$(unzip -Z -- "$archive" 2>/dev/null)"; then
    fail "archive: $name cannot be read"
    stop
  fi
  bad="$(grep -F '\' <<< "$listing" || true)"
  if [[ -n "$bad" ]]; then
    fail "archive: entries of $name hold a backslash: $(printable <<< "$bad")"
    stop
  fi
  bad="$(grep -E '(^|/)\.\.(/|$)|^/|^[A-Za-z]:' <<< "$listing" || true)"
  if [[ -n "$bad" ]]; then
    fail "archive: entries of $name leave the folder: $(printable <<< "$bad")"
    stop
  fi
  # Names that Windows maps onto another file: < > : | " * ? anywhere (node.exe::$DATA is a
  # stream of node.exe), and a path segment that ends in a dot or a space (Windows drops
  # them). What lands on Windows must be what was checked here.
  bad="$(grep -E '[<>:|"*?]|[. ](/|$)' <<< "$listing" || true)"
  if [[ -n "$bad" ]]; then
    fail "archive: entries of $name hold a name Windows changes (< > : | \" * ? or a segment ending in . or a space): $(printable <<< "$bad")"
    stop
  fi
  bad="$(LC_ALL=C tr '[:upper:]' '[:lower:]' <<< "$listing" | LC_ALL=C sort | uniq -d)"
  if [[ -n "$bad" ]]; then
    fail "archive: duplicate entry names in $name: $(printable <<< "$bad")"
    stop
  fi
  if grep -qE '^l' <<< "$details"; then
    fail "archive: symlink entries in $name: $(grep -E '^l' <<< "$details" | printable)"
    stop
  fi
  total="$(sed -nE 's/^[0-9]+ files?, ([0-9]+) bytes uncompressed, .*/\1/p' <<< "$details")"
  if [[ ! "$total" =~ ^[0-9]{1,15}$ ]] || (( 10#$total > size_ceiling )); then
    fail "archive: $name unpacks to more than $size_ceiling bytes, or its size cannot be read"
    stop
  fi
  if ! unzip -tqq -- "$archive" > /dev/null 2>&1; then
    fail "archive: $name cannot be read"
    stop
  fi
}

list_safely "$zip_copy"
zip_listing="$listing"
list_safely "$nupkg_copy"
nupkg_listing="$listing"

# 2. The zip: the required entries.
template_files=(Directory.Build.props Directory.Build.targets Directory.Packages.props Parked.csproj nuget.config)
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
  parked-template/Parked.csproj
  parked-template/Directory.Build.props
  parked-template/Directory.Build.targets
  parked-template/Directory.Packages.props
  parked-template/nuget.config
)
for entry in "${required[@]}"; do
  if ! grep -qxF -- "$entry" <<< "$zip_listing"; then
    fail "zip: entry missing: $entry"
  fi
done

# parked-template/ (in any case: Windows folds it) is exactly these files: its root holds one
# project file, Parked.csproj.
template_entries="$(grep -iE '^parked-template/' <<< "$zip_listing" | LC_ALL=C sort || true)"
template_expected="$(printf 'parked-template/%s\n' "${template_files[@]}" | LC_ALL=C sort)"
if [[ "$template_entries" != "$template_expected" ]]; then
  fail "template: parked-template/ is not exactly $(printable <<< "$template_expected")"
fi

# The allow-list: an entry is one of the required entries (so a top-level file is one of the
# required top-level files), or lies in the driver package or the Windows node of the driver;
# parked-template/ (any case) is checked to be exactly its five files above. Any other entry
# is forbidden: another node of the driver, a browser, a stray DLL or file.
outside="$(grep -vxF -f <(printf '%s\n' "${required[@]}") <<< "$zip_listing" |
  grep -vE '^\.playwright/package/.|^\.playwright/node/win32_x64/.' |
  grep -viE '^parked-template/' || true)"
# The deny-list, over every entry, the allowed ones too: matched on every path segment,
# case-insensitively. The test side (NUnit, the Playwright NUnit adapter, Uicheck.Testing)
# belongs to the package and the parked-test project, never to the executable.
denied="$(grep -iE '(^|/)([^/]*\.pdb|[^/]*\.xml|chrome[^/]*|ms-playwright|sites\.json|state|nunit[^/]*\.dll|uicheck\.testing\.dll|microsoft\.playwright\.(nunit|testadapter)\.dll|verify[^/]*)(/|$)' <<< "$zip_listing" || true)"
forbidden="$(printf '%s\n%s\n' "$outside" "$denied" | grep -v '^$' | LC_ALL=C sort -u || true)"
if [[ -n "$forbidden" ]]; then
  fail "zip: forbidden entries: $(printable <<< "$forbidden")"
fi

# -n: never overwrite (and never ask on the terminal); the duplicates are refused above.
unpacked="$scratch/uicheck"
unpacked_ok=1
if ! unzip -n -qq -- "$zip_copy" -d "$unpacked" > /dev/null 2>&1 < /dev/null; then
  fail "zip: $zip_name cannot be unpacked"
  unpacked_ok=0
fi
# Whatever the listing said: no symlink may come out of the zip.
links="$(find "$unpacked" -type l -printf '%P\n' 2>/dev/null || true)"
if [[ -n "$links" ]]; then
  fail "archive: symlinks unpacked from $zip_name: $(printable <<< "$links")"
  stop
fi

if (( unpacked_ok == 1 )); then
  # The project of a parkDir: each file is the output of the one generation for this
  # version, byte for byte (a missing file is reported above).
  template="$unpacked/parked-template"
  expected_template="$scratch/expected-template"
  if ! sh "$repo_root/scripts/parked-template.sh" "$package_version" "$expected_template"; then
    fail "template: scripts/parked-template.sh $package_version failed"
  else
    for file in "${template_files[@]}"; do
      if [[ -f "$template/$file" ]] && ! cmp -s -- "$expected_template/$file" "$template/$file"; then
        fail "template: parked-template/$file is not the file scripts/parked-template.sh writes for $package_version"
      fi
    done
  fi

  # Framework-dependent on .NET 10.
  runtimeconfig="$unpacked/uicheck.runtimeconfig.json"
  if [[ ! -f "$runtimeconfig" ]] ||
    ! jq -e '.runtimeOptions
             | (has("includedFrameworks") | not)
               and ([.framework // empty, (.frameworks // [])[]]
                    | any(.name == "Microsoft.NETCore.App" and (.version | startswith("10."))))' \
      "$runtimeconfig" > /dev/null 2>&1; then
    fail "zip: runtimeconfig: not framework-dependent on Microsoft.NETCore.App 10.x"
  fi

  # The managed entry runs here, only from a zip that passed every check so far.
  if (( failures != 0 )); then
    printf 'verify-release: run: skipped (failed checks before it: %d)\n' "$failures"
  else
    printed=""
    if ! printed="$(dotnet "$unpacked/uicheck.dll" --version 2>/dev/null)"; then
      fail "run: dotnet uicheck.dll --version failed"
    elif [[ "$printed" != "$version" && "$printed" != "$version+"* ]]; then
      fail "run: --version printed '$(printable <<< "$printed")', expected $version or $version+<suffix>"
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
        fail "run: the skill ends '$(printable <<< "$last_line")', expected 'uicheck $(printable <<< "$printed")'"
      fi
    fi
  fi
fi

# 3. The package: exactly the parts of a package and the three DLLs.
nuspec_entry="Uicheck.Testing.nuspec"
package_required=(
  "$nuspec_entry"
  lib/net10.0/Uicheck.Testing.dll
  lib/net10.0/Uicheck.Core.dll
  lib/net10.0/Uicheck.Acuui.dll
)
for entry in "${package_required[@]}"; do
  if ! grep -qxF -- "$entry" <<< "$nupkg_listing"; then
    fail "package: entry missing: $entry"
  fi
done
unexpected="$(grep -vxE '\[Content_Types\]\.xml|_rels/\.rels|package/services/metadata/core-properties/([0-9a-f]+|nuget)\.psmdcp|Uicheck\.Testing\.nuspec|lib/net10\.0/Uicheck\.(Testing|Core|Acuui)\.dll|lib/net10\.0/Uicheck\.Testing\.xml' <<< "$nupkg_listing" || true)"
if [[ -n "$unexpected" ]]; then
  fail "package: unexpected entries: $(printable <<< "$unexpected")"
fi

# The core and the layer are compiled twice (for the zip, then for the package): the two
# builds must give the same bytes.
if (( unpacked_ok == 1 )); then
  for dll in Uicheck.Core.dll Uicheck.Acuui.dll; do
    if [[ -f "$unpacked/$dll" ]] && grep -qxF -- "lib/net10.0/$dll" <<< "$nupkg_listing"; then
      zip_hash="$(sha256sum < "$unpacked/$dll")" || zip_hash="unreadable"
      package_hash="$(unzip -p -- "$nupkg_copy" "lib/net10.0/$dll" 2>/dev/null | sha256sum)" || package_hash="unreadable"
      if [[ "$zip_hash" == "unreadable" || "$zip_hash" != "$package_hash" ]]; then
        fail "package: lib/net10.0/$dll is not the $dll of the zip (SHA-256)"
      fi
    fi
  done
fi

# The nuspec: no comment, DTD, CDATA or entity (each could hide or change what the greps
# below see), then, on the text with its line ends and tabs made spaces, the id, the version
# and exactly the three dependencies at their exact pins.
pin_of() {
  sed -n "s|^ *<PackageVersion Include=\"$1\" Version=\"\(\[[^\"]*\]\)\" */>.*|\1|p" "$repo_root/Directory.Packages.props"
}
nuspec=""
if ! nuspec="$(unzip -p -- "$nupkg_copy" "$nuspec_entry" 2>/dev/null)" || [[ -z "$nuspec" ]]; then
  fail "package: $nuspec_entry cannot be read"
elif grep -qF -e '<!--' -e '<!DOCTYPE' -e '<![CDATA[' -e '&' <<< "$nuspec"; then
  fail "package: the nuspec holds a comment, a DTD, a CDATA section or an entity (<!--, <!DOCTYPE, <![CDATA[ or &)"
else
  flat="$(tr '\n\t\r' '   ' <<< "$nuspec")"
  ids="$(grep -oE '<id([[:space:]/][^>]*)?>[^<]*' <<< "$flat" || true)"
  if [[ "$ids" != '<id>Uicheck.Testing' ]]; then
    fail "package: the nuspec id is not Uicheck.Testing"
  fi
  versions="$(grep -oE '<version([[:space:]/][^>]*)?>[^<]*' <<< "$flat" || true)"
  if [[ "$versions" != "<version>$package_version" ]]; then
    fail "package: the nuspec version is not $package_version"
  fi
  groups="$(grep -oE '<group([[:space:]/][^>]*)?>' <<< "$flat" || true)"
  if [[ "$groups" != '<group targetFramework="net10.0">' ]]; then
    fail "package: the dependencies are not one group for net10.0: $(printable <<< "$groups")"
  fi
  # A dependency the sed cannot read (no id, no version, or another order) stays as its raw
  # tag and so differs from the expected list.
  declared="$(grep -oE '<dependency([[:space:]/][^>]*)?>' <<< "$flat" |
    sed -E 's|^<dependency[[:space:]]+id="([^"]*)"[[:space:]]+version="([^"]*)"[[:space:]/][^>]*>$|\1 \2|' | LC_ALL=C sort || true)"
  expected="$(for id in Microsoft.Playwright Microsoft.Playwright.NUnit NUnit; do
    printf '%s %s\n' "$id" "$(pin_of "$id")"
  done | LC_ALL=C sort)"
  if grep -qiE '^(verify|uicheck)' <<< "$declared"; then
    fail "package: forbidden dependencies: $(grep -iE '^(verify|uicheck)' <<< "$declared" | printable)"
  fi
  if [[ "$declared" != "$expected" ]]; then
    fail "package: the dependencies are '$(printable ';' <<< "$declared")', expected '$(printable ';' <<< "$expected")'"
  fi
  if grep -qF '@' <<< "$nuspec"; then
    fail "package: the nuspec holds an e-mail address"
  fi
fi

if (( failures == 0 )); then
  printf 'verify-release: OK %s (%s entries), %s (%s entries)\n' \
    "$zip_name" "$(wc -l <<< "$zip_listing" | tr -d ' ')" \
    "$nupkg_name" "$(wc -l <<< "$nupkg_listing" | tr -d ' ')"
  exit 0
fi
printf 'verify-release: %d check(s) failed\n' "$failures"
exit 1
