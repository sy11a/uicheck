#!/usr/bin/env bash
# The release zip of one version (decision 0002 B11): `dotnet publish` for win-x64,
# framework-dependent on .NET 10, no browsers inside, with a SHA-256 file beside it.
#
#   scripts/release.sh <x.y.z> [--allow-dirty]
#
# The script refuses a dirty working tree (the zip must be the build of a commit) and a
# version that is not x.y.z. --allow-dirty is for a test run only: it prints a warning
# line and goes on, and the zip is named uicheck-<x.y.z>-dirty-win-x64.zip, so a test
# build never carries a release name. The output names the commit (git rev-parse HEAD).
#
# The publish runs with ContinuousIntegrationBuild=true, which turns on the locked
# restore (Directory.Build.props): the lock files hold the win-x64 section because
# Uicheck.csproj declares the runtime identifiers.
#
# The zip is reproducible: the names are sorted, every timestamp is fixed, and `zip -X`
# leaves out the extra attributes (owner, times) of the file system. Its hash goes to
# <zip>.sha256 in the format of `sha256sum` (`<hash>  <zip name>`), written inside
# artifacts/release so that `sha256sum -c` runs there. The script ends with
# scripts/verify-release.sh on the zip.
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

for tool in git dotnet zip sha256sum find touch; do
  command -v "$tool" > /dev/null || die "$tool is not on the PATH"
done

# The zip is the build of a commit: a dirty tree is refused unless the run says it is
# a test.
commit="$(git rev-parse HEAD)" || die "git rev-parse HEAD failed"
status="$(git status --porcelain)" || die "git status failed"
dirty=""
if [[ -n "$status" ]]; then
  if (( allow_dirty == 0 )); then
    die "the working tree is dirty (commit or stash first; --allow-dirty for a test run)"
  fi
  printf 'release: WARNING the working tree is dirty: this zip is a test build, not a release\n' >&2
  # A test build never carries a release name.
  dirty="-dirty"
fi

release_dir="artifacts/release"
stage_root="$release_dir/stage"
stage="$stage_root/uicheck"
zip_name="uicheck-$version$dirty-win-x64.zip"
zip_path="$release_dir/$zip_name"

mkdir -p -- "$release_dir"
rm -rf -- "$stage_root"
rm -f -- "$zip_path" "$zip_path.sha256"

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

(cd -- "$release_dir" && sha256sum -- "$zip_name" > "$zip_name.sha256") ||
  die "sha256sum failed"

rm -rf -- "$stage_root"

printf 'release: %s\n' "$zip_path"
printf 'release: commit %s\n' "$commit"
printf 'release: %s\n' "$(cat -- "$zip_path.sha256")"

bash scripts/verify-release.sh "$zip_path"
