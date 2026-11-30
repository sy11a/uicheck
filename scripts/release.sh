#!/usr/bin/env bash
# The release of one version (decision 0002 B11): the zip of the executable and the
# Uicheck.Testing package, with one SHA-256 file over both.
#
#   scripts/release.sh <x.y.z> [--allow-dirty]
#
# The script refuses a version that is not x.y.z, and a build that is not of a published
# commit: a dirty working tree (a change, an untracked or an ignored file in src, scripts,
# tests, Uicheck.slnx, Directory.*.props or nuget.config; ignored bin/ and obj/ excepted), a
# HEAD that is not refs/heads/master, or a HEAD that refs/remotes/origin/master does not hold
# (not pushed; the script never fetches, so push and fetch first). --allow-dirty is for a test
# run only: for each of those three it prints a warning line and goes on, and every name
# carries -dirty, so a test build never carries a release name. The output names the commit
# (git rev-parse HEAD) and the URL of origin (git remote get-url origin, without a user
# part). It refuses an artifacts/ or
# artifacts/release that is a symlink (the rm -rf below would reach outside the checkout). In
# artifacts/release:
#
#   uicheck-<v>-win-x64.zip     `dotnet publish` for win-x64, framework-dependent on
#                               .NET 10, no browsers inside, and parked-template/: the
#                               project of a parkDir (below);
#   Uicheck.Testing.<v>.nupkg   the base of the parked tests: Uicheck.Testing.dll and the
#                               DLLs of Uicheck.Core and Uicheck.Acuui in lib/net10.0/;
#   uicheck-<v>.sha256          two lines in the format of `sha256sum` (`<hash>  <name>`):
#                               the zip, then the package. It is written inside
#                               artifacts/release so that `sha256sum -c` runs there.
#
# The hash file proves that the bytes are whole, not where they come from: whoever can replace
# the zip can replace the hash file beside it. Nothing is signed (decision 0002 B11 leaves
# signing out) and no second channel publishes the hash: the hash lines this script prints are
# the record of the build, to be compared with the hash file of a release that is handed on.
#
# where <v> is x.y.z, or x.y.z-dirty for a test run. The assemblies carry x.y.z in both
# cases; the package version is <v>.
#
# parked-template/ is written by scripts/parked-template.sh <v> (its header lists the five
# files), from tests/Uicheck.Parked.Template, the one source of the project of a parkDir,
# and the pins of Directory.Packages.props. uicheck run (M3) refuses a parkDir that breaks
# the rules of these files; scripts/verify-release.sh runs scripts/parked-template.sh again
# and compares the five files of the zip with its output byte for byte.
#
# Every restore is locked (Directory.Build.props: ContinuousIntegrationBuild=true): the lock
# files hold the win-x64 section because Uicheck.csproj declares the runtime identifiers.
# Only this script packs: a build of the solution never does.
#
# The zip is reproducible: the names are sorted, every timestamp is fixed, and `zip -X`
# leaves out the extra attributes (owner, times) of the file system. The package is not
# held to that: `dotnet pack` of SDK 11 names its core-properties part nuget.psmdcp (older
# SDKs used a random id) and stamps its entries with the time of the pack; the hash file
# binds the bytes of this run all the same. The script ends with scripts/verify-release.sh
# on the hash file.
#
# It never tags, pushes or uploads.

set -euo pipefail

repo_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd -- "$repo_root"

die() {
  printf 'release: %s\n' "$1" >&2
  exit 1
}

usage() {
  die "usage: scripts/release.sh <x.y.z> [--allow-dirty]"
}

version=""
allow_dirty=0
for argument in "$@"; do
  case "$argument" in
    --allow-dirty)
      allow_dirty=1
      ;;
    -*)
      usage
      ;;
    *)
      if [[ -n "$version" ]]; then
        usage
      fi
      version="$argument"
      ;;
  esac
done

if [[ -z "$version" ]]; then
  usage
fi
if [[ ! "$version" =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ ]]; then
  die "the version must be x.y.z: $version"
fi

for tool in git dotnet zip sha256sum find touch sh; do
  command -v "$tool" > /dev/null || die "$tool is not on the PATH"
done

# The release is the build of a published commit: a dirty tree, a HEAD off master and a HEAD
# that origin/master does not hold are refused unless the run says it is a test.
commit="$(git rev-parse HEAD)" || die "git rev-parse HEAD failed"
# The rule of a clean tree: no change, no untracked file and no ignored file in what the build
# reads (an ignored *.user beside a project is imported by MSBuild), whatever
# status.showUntrackedFiles says; only the ignored build outputs under bin/ and obj/ are left
# out, by their path.
status_all="$(git status --porcelain --untracked-files=all --ignored -- \
  src scripts tests Uicheck.slnx 'Directory.*.props' nuget.config)" || die "git status failed"
build_output='^!! "?([^"]*/)?(bin|obj)/'
status=""
while IFS= read -r line; do
  if [[ -n "$line" && ! "$line" =~ $build_output ]]; then
    status+="$line"$'\n'
  fi
done <<< "$status_all"
# The full name of the ref: --short also gives master for a HEAD on refs/tags/master.
branch="$(git symbolic-ref -q HEAD || true)"
# Which repository origin is: the script never fetches, so origin/master is what the last
# fetch saw. A user part of the URL (a token) is never printed.
origin_url="$(git remote get-url origin 2>/dev/null || true)"
if [[ "$origin_url" =~ ^([A-Za-z][A-Za-z0-9+.-]*://)[^/@]*@(.*)$ ]]; then
  origin_url="${BASH_REMATCH[1]}${BASH_REMATCH[2]}"
fi
dirty=""
test_build() {
  if (( allow_dirty == 0 )); then
    die "$1 (--allow-dirty for a test run)"
  fi
  printf 'release: WARNING %s: this is a test build, not a release\n' "$2" >&2
  # A test build never carries a release name.
  dirty="-dirty"
}
if [[ -n "$status" ]]; then
  test_build "the working tree is dirty: commit or stash first" "the working tree is dirty"
fi
if [[ "$branch" != "refs/heads/master" ]]; then
  test_build "HEAD is not on the branch master" "HEAD is not on the branch master"
fi
if ! git merge-base --is-ancestor HEAD refs/remotes/origin/master 2>/dev/null; then
  test_build "origin/master does not hold HEAD: push and fetch first" "origin/master does not hold HEAD"
fi

package_version="$version$dirty"
release_dir="artifacts/release"
stage_root="$release_dir/stage"
stage="$stage_root/uicheck"
zip_name="uicheck-$package_version-win-x64.zip"
zip_path="$release_dir/$zip_name"
nupkg_name="Uicheck.Testing.$package_version.nupkg"
nupkg_path="$release_dir/$nupkg_name"
hash_name="uicheck-$package_version.sha256"
hash_path="$release_dir/$hash_name"

# No link on the way to the folders the script empties: rm -rf would follow a linked
# artifacts/ or artifacts/release out of the checkout.
for folder in artifacts "$release_dir" "$stage_root"; do
  if [[ -L "$folder" ]]; then
    die "$folder is a symlink"
  fi
done
mkdir -p -- "$release_dir"
if [[ -L artifacts || -L "$release_dir" || ! -d "$release_dir" ]]; then
  die "$release_dir is not a folder of the checkout"
fi
rm -rf -- "$stage_root"
rm -f -- "$zip_path" "$zip_path.sha256" "$nupkg_path" "$hash_path"

# 1. The zip.
#
# The restore runs first, locked and without a runtime identifier: `-r` on the publish
# would reach the restore of the whole graph, and Uicheck.Core and Uicheck.Acuui (which
# are RID-agnostic) would fail the locked restore (NU1004). Uicheck.csproj declares
# win-x64, so its lock file and assets file hold the win-x64 target the publish needs;
# the build drops the runtime identifier for the RID-agnostic references.
dotnet restore src/Uicheck/Uicheck.csproj --locked-mode ||
  die "dotnet restore --locked-mode failed (the lock files do not match the projects)"

# `dotnet publish` has no --no-incremental: the build runs first with it, so that no
# stale bin/ or obj/ output feeds the zip, and the publish reuses that build.
build_properties=(
  -c Release
  -r win-x64
  --self-contained false
  -p:Version="$version"
  -p:ContinuousIntegrationBuild=true
  -p:SatelliteResourceLanguages=en
)
dotnet build src/Uicheck/Uicheck.csproj --no-restore --no-incremental "${build_properties[@]}" ||
  die "dotnet build --no-incremental failed"

dotnet publish src/Uicheck/Uicheck.csproj --no-build "${build_properties[@]}" -o "$stage" ||
  die "dotnet publish failed"

# No symbols and no documentation files in the zip.
find "$stage" -type f \( -name '*.pdb' -o -name '*.xml' \) -delete

# Only the Windows node of the Playwright driver: the publish on a Linux machine also
# copies the node of the build machine (.playwright/node/linux-x64), which a win-x64
# zip has no use for. The licence notice of node (.playwright/node/LICENSE) stays.
find "$stage/.playwright/node" -mindepth 1 -maxdepth 1 ! -name win32_x64 ! -name LICENSE -exec rm -rf -- {} +

# The project of a parkDir: the one generation, from its one source in the repository.
sh scripts/parked-template.sh "$package_version" "$stage/parked-template" ||
  die "scripts/parked-template.sh failed"

# Fixed modes, so that the bytes of the zip do not depend on the umask.
chmod -R u=rwX,go=rX -- "$stage"

# Fixed timestamps (the zip format keeps local time: TZ=UTC makes it the same on every
# machine) and sorted names, so that two runs over the same commit give the same bytes.
export TZ=UTC
find "$stage" -exec touch -h -d '2000-01-01 00:00:00' {} +

entries="$(cd -- "$stage" && find . -mindepth 1 \( -type f -o -type l \) -printf '%P\n' | LC_ALL=C sort)" ||
  die "cannot list the published files"
if [[ -z "$entries" ]]; then
  die "the publish produced no file"
fi

zip_abs="$repo_root/$zip_path"
(cd -- "$stage" && printf '%s\n' "$entries" | zip -X -D -q -@ "$zip_abs") ||
  die "zip failed"

rm -rf -- "$stage_root"

# 2. The package, after the zip: its own locked restore, a build with no stale output, and
#    the pack of that build (--no-build: one compile, and the package holds exactly the
#    DLLs that build wrote; Uicheck.Testing.csproj turns off the build of the referenced
#    projects under NoBuild).
dotnet restore src/Uicheck.Testing/Uicheck.Testing.csproj --locked-mode ||
  die "dotnet restore --locked-mode of Uicheck.Testing failed (the lock files do not match the projects)"

pack_properties=(
  -c Release
  -p:Version="$version"
  -p:ContinuousIntegrationBuild=true
  -p:SatelliteResourceLanguages=en
)
# MSBuild also reads the environment (NoBuild, OutputPath, MSBUILD*) and a Directory.Build.rsp: run on the operator's own, clean shell.
dotnet build src/Uicheck.Testing/Uicheck.Testing.csproj --no-restore --no-incremental "${pack_properties[@]}" ||
  die "dotnet build --no-incremental of Uicheck.Testing failed"

dotnet pack src/Uicheck.Testing/Uicheck.Testing.csproj --no-restore --no-build "${pack_properties[@]}" \
  -p:PackageVersion="$package_version" -o "$release_dir" ||
  die "dotnet pack failed"
if [[ ! -f "$nupkg_path" ]]; then
  die "dotnet pack wrote no $nupkg_name"
fi

# 3. One hash file over both.
(cd -- "$release_dir" && sha256sum -- "$zip_name" "$nupkg_name" > "$hash_name") ||
  die "sha256sum failed"

printf 'release: %s\n' "$zip_path"
printf 'release: %s\n' "$nupkg_path"
printf 'release: commit %s\n' "$commit"
printf 'release: origin %s (as of the last fetch)\n' "${origin_url:-none}"
while IFS= read -r line; do
  printf 'release: %s\n' "$line"
done < "$hash_path"

bash scripts/verify-release.sh "$hash_path"
