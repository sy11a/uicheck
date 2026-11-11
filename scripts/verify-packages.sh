#!/usr/bin/env bash
# The signature gate of the locked packages (decision 0002 B10 and the operator's
# amendment of 2026-11-11): every locked package except Sy11a.* must carry a trusted
# signature, and a Microsoft.* or System.* package must also carry a Microsoft author
# signature. Sy11a.Analyzers is unsigned (NU3004) and comes from the operator's own
# GitHub Packages feed, so it is skipped.
#
# The trusted signers live in scripts/trusted-signers.txt:
#
#   repository <SHA256>        the nuget.org repository signer
#   author-microsoft <SHA256>  the Microsoft Corporation author signer
#   author <id-glob> <SHA256>  a third-party author signer, for the ids of <id-glob>
#
# `dotnet nuget verify --certificate-fingerprint` compares the fingerprint with the
# signing certificate of the package: the author certificate when the package carries an
# author signature, otherwise the repository certificate. The first run therefore takes
# the fingerprints of every trusted signer (a package signed by any of them is
# accepted), and the second run, for the Microsoft.* and System.* packages, takes the
# Microsoft author fingerprints alone. The third-party author fingerprints join the
# first run only, and only for the ids their glob matches: they never satisfy the
# Microsoft author run.
#
# Every package is bound to its lock file: the content hash that `dotnet nuget verify`
# reports must be the contentHash of the lock file, and the hash of the package file
# (base64(sha512(file))) must be the hash NuGet wrote next to it in the cache
# (<id>.<version>.nupkg.sha512). The lock file holds the content hash of the package,
# which is not the hash of the package file: the two are different hashes.
#
# The packages live in the global packages folder: NUGET_PACKAGES when the environment
# sets it, else the folder `dotnet nuget locals global-packages --list` reports. The
# dotnet tools of .config/dotnet-tools.json (the sy11a.* ones) are outside every lock
# file: they come from the "github" source alone, and the gate never sees them.
#
# The script restores in locked mode first (`dotnet restore Uicheck.slnx --locked-mode`),
# so that no restore rewrites the lock files the gate trusts. VERIFY_SKIP_RESTORE=1 skips
# that restore.
#
# The script fails closed: a missing nupkg, a missing lock file, a lock file that cannot
# be read, an entry without a resolved version, an empty fingerprint list, an unknown
# signer kind, a malformed fingerprint or a failed verification ends with exit code 1.
#
#   scripts/verify-packages.sh

set -euo pipefail

repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd -- "$repo_root"

signers_file="scripts/trusted-signers.txt"

repository_fingerprints=()
author_fingerprints=()
third_party_globs=()
third_party_fingerprints=()
third_party_matches=()

failures=0
skipped=0
verified=0

die() {
  printf 'verify-packages: %s\n' "$1" >&2
  exit 1
}

lower() {
  printf '%s' "$1" | tr '[:upper:]' '[:lower:]'
}

# The packages folder: NUGET_PACKAGES when the environment sets it, else the global
# packages folder of the SDK.
packages_root=""
resolve_packages_root() {
  if [[ -n "${NUGET_PACKAGES:-}" ]]; then
    packages_root="$NUGET_PACKAGES"
  else
    local output
    local line
    output="$(dotnet nuget locals global-packages --list 2>&1)" ||
      die "cannot resolve the global packages folder"
    line="$(grep -m1 'global-packages:' <<< "$output")" ||
      die "dotnet nuget locals reports no global packages folder"
    packages_root="${line#*global-packages:}"
    packages_root="${packages_root#"${packages_root%%[![:space:]]*}"}"
    packages_root="${packages_root%/}"
    if [[ -z "$packages_root" ]]; then
      die "dotnet nuget locals reports no global packages folder"
    fi
  fi
}

# The lock files are the truth: a restore in locked mode may not rewrite them.
# VERIFY_SKIP_RESTORE=1 skips the restore (the packages are already in the cache).
restore_locked() {
  if [[ "${VERIFY_SKIP_RESTORE:-0}" == "1" ]]; then
    return
  fi
  if ! dotnet restore Uicheck.slnx --locked-mode; then
    die "dotnet restore Uicheck.slnx --locked-mode failed"
  fi
}

# Every fingerprint is the SHA-256 hash of a signing certificate: 64 hex digits.
validate_fingerprint() {
  local fingerprint="$1"
  if [[ ! "$fingerprint" =~ ^[0-9A-Fa-f]{64}$ ]]; then
    die "$signers_file has a malformed fingerprint: $fingerprint"
  fi
}

# The trusted signers, read from the signer file. An empty list is a broken gate.
read_signers() {
  if [[ ! -f "$signers_file" ]]; then
    die "$signers_file is missing"
  fi

  local raw
  local line
  local kind
  local field
  local rest
  while IFS= read -r raw || [[ -n "$raw" ]]; do
    raw="${raw%$'\r'}"
    line="${raw%%#*}"
    read -r kind field rest <<< "$line"
    kind="${kind:-}"
    field="${field:-}"
    case "$kind" in
      repository | author-microsoft)
        if [[ -n "${rest:-}" ]]; then
          die "$signers_file has a malformed line: $raw"
        fi
        validate_fingerprint "$field"
        if [[ "$kind" == "repository" ]]; then
          repository_fingerprints+=("$field")
        else
          author_fingerprints+=("$field")
        fi
        ;;
      author)
        # author <id-glob> <SHA256>: the glob names the ids the signer may sign, the
        # fingerprint the signing certificate. The glob is matched case-insensitively.
        if [[ -z "$field" || -z "${rest:-}" || "$rest" == *[[:space:]]* ]]; then
          die "$signers_file has a malformed author line: $raw"
        fi
        validate_fingerprint "$rest"
        third_party_globs+=("$(lower "$field")")
        third_party_fingerprints+=("$rest")
        ;;
      "")
        ;;
      *)
        die "$signers_file has an unknown signer kind: $kind"
        ;;
    esac
  done < "$signers_file"

  if (( ${#repository_fingerprints[@]} == 0 )); then
    die "$signers_file has no repository signer"
  fi
  if (( ${#author_fingerprints[@]} == 0 )); then
    die "$signers_file has no Microsoft author signer"
  fi
}

# The third-party author fingerprints that may sign the package: the ones whose id
# glob matches the id of the package. The glob and the id are lowercase, so the match
# is case-insensitive.
collect_third_party() {
  local lower_id="$1"
  local index
  third_party_matches=()
  for (( index = 0; index < ${#third_party_globs[@]}; index++ )); do
    if [[ "$lower_id" == ${third_party_globs[$index]} ]]; then
      third_party_matches+=("${third_party_fingerprints[$index]}")
    fi
  done
}

# The lock files of the repository, under src/ and tests/ (the test directory comes with
# the test projects).
lock_files=()
collect_lock_files() {
  local directory
  local file
  local output
  for directory in src tests; do
    if [[ ! -d "$directory" ]]; then
      continue
    fi
    output="$(find "$directory" -name 'packages.lock.json' -type f | sort)" ||
      die "cannot list the lock files under $directory"
    while IFS= read -r file; do
      if [[ -n "$file" ]]; then
        lock_files+=("$file")
      fi
    done <<< "$output"
  done

  if (( ${#lock_files[@]} == 0 )); then
    die "no packages.lock.json found under src/ or tests/"
  fi
}

# Every project of the repository must be locked.
check_projects_are_locked() {
  local directory
  local project
  local output
  for directory in src tests; do
    if [[ ! -d "$directory" ]]; then
      continue
    fi
    output="$(find "$directory" -name '*.csproj' -type f | sort)" ||
      die "cannot list the projects under $directory"
    while IFS= read -r project; do
      if [[ -n "$project" && ! -f "$(dirname -- "$project")/packages.lock.json" ]]; then
        printf 'verify-packages: FAIL %s: no packages.lock.json next to the project\n' "$project"
        failures=$((failures + 1))
      fi
    done <<< "$output"
  done
}

# The locked packages: the id, the resolved version and the content hash of every
# direct and transitive package, deduplicated. The projects of the solution hold no
# package: they are skipped.
packages=()
collect_packages() {
  local entries=()
  local lock_file
  local output
  local entry
  local id
  local version
  local content_hash
  local sorted
  for lock_file in "${lock_files[@]}"; do
    if [[ ! -f "$lock_file" ]]; then
      die "$lock_file is missing"
    fi
    output="$(jq -r 'if (.dependencies | type) != "object" then
                    error("the lock file holds no dependencies")
                  else
                    [.dependencies
                     | to_entries[]
                     | .value
                     | to_entries[]
                     | select(.value.type != "Project")
                     | "\(.key)|\(.value.resolved // "")|\(.value.contentHash // "")"]
                    | .[]
                  end' "$lock_file")" ||
      die "cannot read the locked packages of $lock_file"
    while IFS= read -r entry; do
      if [[ -z "$entry" ]]; then
        continue
      fi
      IFS='|' read -r id version content_hash <<< "$entry"
      if [[ -z "$version" ]]; then
        die "$lock_file: the entry $id has no resolved version"
      fi
      if [[ -z "$content_hash" ]]; then
        die "$lock_file: the entry $id has no content hash"
      fi
      entries+=("$entry")
    done <<< "$output"
  done

  if (( ${#entries[@]} == 0 )); then
    die "the lock files hold no package"
  fi

  sorted="$(printf '%s\n' "${entries[@]}" | sort -u)" || die "cannot sort the locked packages"
  mapfile -t packages <<< "$sorted"
}

# The verification of one package with a list of fingerprints. The exit code of
# `dotnet nuget verify` is the verdict; its output is the reason.
verify_package() {
  local nupkg="$1"
  shift
  local args=()
  local fingerprint
  for fingerprint in "$@"; do
    args+=(--certificate-fingerprint "$fingerprint")
  done
  dotnet nuget verify --all "$nupkg" "${args[@]}" 2>&1
}

# The content hash of the verified package, as `dotnet nuget verify` reports it.
package_content_hash() {
  printf '%s\n' "$1" | sed -n 's/^Content hash: //p'
}

restore_locked
resolve_packages_root
read_signers
collect_lock_files
check_projects_are_locked
collect_packages

for entry in "${packages[@]}"; do
  IFS='|' read -r id version content_hash <<< "$entry"
  lower_id="$(lower "$id")"
  lower_version="$(lower "$version")"

  # Sy11a.* is unsigned and comes from the operator's own feed (the amendment).
  if [[ "$lower_id" == sy11a.* ]]; then
    skipped=$((skipped + 1))
    continue
  fi

  nupkg="$packages_root/$lower_id/$lower_version/$lower_id.$lower_version.nupkg"
  if [[ ! -f "$nupkg" ]]; then
    printf 'verify-packages: FAIL %s %s: the package file is missing: %s\n' "$id" "$version" "$nupkg"
    failures=$((failures + 1))
    continue
  fi

  # The package file must be the one NuGet put in the cache: its hash must be the hash
  # NuGet wrote next to it.
  file_hash_file="$packages_root/$lower_id/$lower_version/$lower_id.$lower_version.nupkg.sha512"
  if [[ ! -f "$file_hash_file" ]]; then
    printf 'verify-packages: FAIL %s %s: the cache holds no hash of the package file: %s\n' "$id" "$version" "$file_hash_file"
    failures=$((failures + 1))
    continue
  fi
  file_hash="$(openssl dgst -sha512 -binary "$nupkg" 2>/dev/null | base64 -w0)" ||
    die "cannot hash the package file $nupkg"
  recorded_file_hash="$(tr -d '[:space:]' < "$file_hash_file")"
  if [[ "$file_hash" != "$recorded_file_hash" ]]; then
    printf 'verify-packages: FAIL %s %s: the package file is not the one NuGet cached\n' "$id" "$version"
    failures=$((failures + 1))
    continue
  fi

  # The package must be signed by one of the trusted signers: the repository signer, the
  # Microsoft author or a third-party author whose glob matches the id.
  collect_third_party "$lower_id"
  run_fingerprints=("${repository_fingerprints[@]}" "${author_fingerprints[@]}" "${third_party_matches[@]}")
  if ! output="$(verify_package "$nupkg" "${run_fingerprints[@]}")"; then
    reason="$(grep -m1 'error: ' <<< "$output" || true)"
    printf 'verify-packages: FAIL %s %s: not signed by a trusted signer%s\n' "$id" "$version" "${reason:+ ($reason)}"
    failures=$((failures + 1))
    continue
  fi

  # The verified package must be the locked one: its content hash must be the hash of
  # the lock file.
  verified_content_hash="$(package_content_hash "$output")"
  if [[ -z "$verified_content_hash" ]]; then
    printf 'verify-packages: FAIL %s %s: the verification reports no content hash\n' "$id" "$version"
    failures=$((failures + 1))
    continue
  fi
  if [[ "$verified_content_hash" != "$content_hash" ]]; then
    printf 'verify-packages: FAIL %s %s: the package is not the locked one (content hash %s, locked %s)\n' \
      "$id" "$version" "$verified_content_hash" "$content_hash"
    failures=$((failures + 1))
    continue
  fi

  # A Microsoft.* or System.* package must also be signed by the Microsoft author: the
  # third-party author signers never satisfy this run.
  if [[ "$lower_id" == microsoft.* || "$lower_id" == system.* ]]; then
    if ! output="$(verify_package "$nupkg" "${author_fingerprints[@]}")"; then
      reason="$(grep -m1 'error: ' <<< "$output" || true)"
      printf 'verify-packages: FAIL %s %s: not signed by the Microsoft author%s\n' "$id" "$version" "${reason:+ ($reason)}"
      failures=$((failures + 1))
      continue
    fi
  fi

  verified=$((verified + 1))
done

printf 'verified %d packages, skipped %d (Sy11a.*), failed %d\n' "$verified" "$skipped" "$failures"

if (( failures == 0 && verified > 0 )); then
  exit 0
fi
exit 1
