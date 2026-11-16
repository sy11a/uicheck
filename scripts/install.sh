#!/usr/bin/env bash
# Installs uicheck from this source checkout (Linux, linux-x64). Non-interactive, no sudo, safe to re-run.
#
#   scripts/install.sh [--prefix <dir>] [--bin-dir <dir>] [--agent claude|opencode|both|none]
#                      [--skip-browsers] [--park-dir <dir>]
#
#   --prefix <dir>     where the builds live (default ${XDG_DATA_HOME:-$HOME/.local/share}/uicheck):
#                      <prefix>/<version>-<sha>/, <prefix>/current -> it, <prefix>/install.log
#   --bin-dir <dir>    where the uicheck link goes (default $HOME/.local/bin)
#   --agent <a>        the skill to install: claude, opencode, both or none
#                      (default both when opencode is on the PATH, else claude); never --force
#   --skip-browsers    does not run uicheck install-browsers
#   --park-dir <dir>   an absolute path: writes the parked project there and packs
#                      Uicheck.Testing into <dir>/packages (never touches <dir>/parked/*.cs)
#   -h, --help         prints this text
#
# The version is the last tag vX.Y.Z reachable from HEAD: X.Y.Z when HEAD is that tag and the
# tree the build reads is clean, else X.Y.Z-dirty. dotnet output goes to <prefix>/install.log.
# Each line is "== <step>", "   ok    ...", "   WARN  ..." or "   FAIL  ..." (FAIL exits 1).
# It never writes sites.json and never runs uicheck login (the operator does, headed).

set -euo pipefail

usage() {
  sed -n '2,/^[^#]/{/^#/s/^# \{0,1\}//p}' "$0"
}

step() { printf '== %s\n' "$1"; }
ok() { printf '   ok    %s\n' "$1"; }
warn() { printf '   WARN  %s\n' "$1"; }
fail() {
  printf '   FAIL  %s\n' "$1"
  exit 1
}
# Prints lines indented, under a FAIL or a WARN.
indent() {
  local line
  while IFS= read -r line; do
    printf '         %s\n' "$line"
  done
}

# ---------------------------------------------------------------- arguments

prefix=""
bin_dir=""
agent=""
skip_browsers=0
park_dir=""
park_given=0

need_value() {
  if [[ $# -lt 2 || -z "$2" ]]; then
    step "Arguments"
    fail "$1 needs a value (see --help)"
  fi
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --prefix)
      need_value "$@"
      prefix="$2"
      shift 2
      ;;
    --bin-dir)
      need_value "$@"
      bin_dir="$2"
      shift 2
      ;;
    --agent)
      need_value "$@"
      agent="$2"
      shift 2
      ;;
    --park-dir)
      need_value "$@"
      park_dir="$2"
      park_given=1
      shift 2
      ;;
    --skip-browsers)
      skip_browsers=1
      shift
      ;;
    -h | --help)
      usage
      exit 0
      ;;
    *)
      step "Arguments"
      fail "unknown argument: $1 (see --help)"
      ;;
  esac
done

case "$agent" in
  "" | claude | opencode | both | none) ;;
  *)
    step "Arguments"
    fail "--agent must be claude, opencode, both or none"
    ;;
esac

# A usable HOME is set, non-empty and absolute.
home=""
if [[ -n "${HOME:-}" && "${HOME}" == /* ]]; then
  home="$HOME"
fi

# A path given on the command line is made absolute against the current directory.
absolute() {
  if [[ "$1" == /* ]]; then
    printf '%s' "$1"
  else
    printf '%s/%s' "$PWD" "$1"
  fi
}

# ---------------------------------------------------------------- 1. prerequisites

step "Prerequisites"

if [[ -z "$prefix" ]]; then
  if [[ -n "${XDG_DATA_HOME:-}" && "${XDG_DATA_HOME}" == /* ]]; then
    prefix="$XDG_DATA_HOME/uicheck"
  elif [[ -n "$home" ]]; then
    prefix="$home/.local/share/uicheck"
  else
    fail "HOME is unset, empty or relative: pass --prefix and --bin-dir"
  fi
else
  prefix="$(absolute "$prefix")"
fi
if [[ -z "$bin_dir" ]]; then
  if [[ -n "$home" ]]; then
    bin_dir="$home/.local/bin"
  else
    fail "HOME is unset, empty or relative: pass --prefix and --bin-dir"
  fi
else
  bin_dir="$(absolute "$bin_dir")"
fi
prefix="${prefix%/}"
bin_dir="${bin_dir%/}"
if [[ -z "$prefix" || -z "$bin_dir" ]]; then
  fail "--prefix and --bin-dir must not be /"
fi

script_dir="$(cd -- "$(dirname -- "$0")" && pwd)" || fail "cannot resolve the directory of the script"
repo_root="$(cd -- "$script_dir/.." && pwd)" || fail "cannot resolve the repository root"
if [[ ! -f "$repo_root/Uicheck.slnx" ]]; then
  fail "no Uicheck.slnx in $repo_root: run the script of a uicheck checkout"
fi
cd -- "$repo_root"
ok "repository $repo_root"

command -v git > /dev/null 2>&1 || fail "git is not on the PATH"
ok "git $(git --version 2>/dev/null | sed -n '1s/^git version //p')"

command -v dotnet > /dev/null 2>&1 || fail "dotnet is not on the PATH"
if ! sdk_version="$(dotnet --version 2>/dev/null)"; then
  needed="$(sed -n 's/^ *"version": *"\([^"]*\)".*/\1/p' global.json 2>/dev/null | head -n 1)"
  printf '   FAIL  %s\n' "dotnet cannot run here: global.json needs SDK ${needed:-?} (rollForward latestPatch)"
  printf '         installed SDKs:\n'
  dotnet --list-sdks 2>&1 | indent || true
  exit 1
fi
ok "dotnet SDK $sdk_version"
ok "prefix $prefix"
ok "bin-dir $bin_dir"

# Sy11a.Analyzers comes from the private feed github of nuget.config; no network here, only the cache.
analyzers_version="$(sed -n 's/.*<PackageVersion Include="Sy11a\.Analyzers" Version="\[\([^]]*\)\]".*/\1/p' \
  Directory.Packages.props 2>/dev/null | head -n 1)" || analyzers_version=""
analyzers_version="${analyzers_version:-?}"
nuget_packages="${NUGET_PACKAGES:-}"
if [[ -z "$nuget_packages" && -n "$home" ]]; then
  nuget_packages="$home/.nuget/packages"
fi
analyzers_dir="${nuget_packages:-<global-packages>}/sy11a.analyzers/$analyzers_version"
if [[ -n "$nuget_packages" && -d "$analyzers_dir" ]]; then
  ok "Sy11a.Analyzers $analyzers_version in $analyzers_dir"
else
  warn "Sy11a.Analyzers $analyzers_version not cached: the restore needs the private feed github"
fi

# The checks that need no build fail here, before it.
if [[ -e "$prefix/current" && ! -L "$prefix/current" ]]; then
  fail "$prefix/current exists and is not a symlink"
fi
uicheck="$bin_dir/uicheck"
if [[ -L "$uicheck" ]]; then
  link_target="$(readlink -- "$uicheck")" || fail "cannot read the link $uicheck"
  if [[ "$link_target" != "$prefix/"* ]]; then
    fail "$uicheck is a link that does not point into $prefix: remove it yourself"
  fi
elif [[ -e "$uicheck" ]]; then
  fail "$uicheck exists and is not a link of this install: remove it yourself"
fi
if [[ $park_given -eq 1 ]]; then
  if [[ "$park_dir" != /* ]]; then
    fail "--park-dir must be an absolute path"
  fi
  park_dir="${park_dir%/}"
  if [[ -z "$park_dir" ]]; then
    fail "--park-dir must not be /"
  fi
  if [[ -e "$park_dir" && ! -d "$park_dir" ]]; then
    fail "$park_dir exists and is not a directory"
  fi
  if [[ -d "$park_dir" && ! -f "$park_dir/Parked.csproj" ]]; then
    if [[ -n "$(ls -A -- "$park_dir")" ]]; then
      fail "$park_dir is not empty and has no Parked.csproj"
    fi
  fi
fi

# ---------------------------------------------------------------- 2. version

step "Version"

tag="$(git describe --tags --abbrev=0 --match 'v[0-9]*' 2>/dev/null)" ||
  fail "no tag vX.Y.Z reachable from HEAD"
if [[ ! "$tag" =~ ^v([0-9]+\.[0-9]+\.[0-9]+)$ ]]; then
  fail "the last tag is not vX.Y.Z: $tag"
fi
base_version="${BASH_REMATCH[1]}"
head_commit="$(git rev-parse HEAD)" || fail "git rev-parse HEAD failed"
tag_commit="$(git rev-parse "$tag^{commit}")" || fail "git rev-parse $tag failed"
short_sha="$(git rev-parse --short HEAD)" || fail "git rev-parse --short HEAD failed"

# Dirty as release.sh sees it: a change, an untracked or an ignored file in what the build
# reads; only the ignored build outputs under bin/ and obj/ are left out.
status_all="$(git status --porcelain --untracked-files=all --ignored -- \
  src scripts tests Uicheck.slnx 'Directory.*.props' nuget.config)" || fail "git status failed"
build_output='^!! "?([^"]*/)?(bin|obj)/'
dirty_tree=0
while IFS= read -r line; do
  if [[ -n "$line" && ! "$line" =~ $build_output ]]; then
    dirty_tree=1
  fi
done <<< "$status_all"

version="$base_version"
if [[ "$head_commit" != "$tag_commit" || $dirty_tree -eq 1 ]]; then
  version="$base_version-dirty"
fi
ok "version $version"
ok "commit $short_sha"
if [[ "$head_commit" != "$tag_commit" ]]; then
  warn "HEAD is not $tag: a -dirty build"
fi
if [[ $dirty_tree -eq 1 ]]; then
  warn "the working tree is dirty: a -dirty build"
fi

# ---------------------------------------------------------------- 3. build

step "Build"

if [[ -e "$prefix" && ! -d "$prefix" ]]; then
  fail "the prefix is not a directory: $prefix"
fi
mkdir -p -- "$prefix" || fail "cannot create $prefix"
log="$prefix/install.log"
staging="$prefix/.staging-$$"
version_dir="$prefix/$version-$short_sha"
current_tmp="$prefix/.current-$$"
bin_tmp=""
# The empty global packages folder of the first restore of the park dir (step 7).
park_packages="$prefix/.park-packages-$$"

cleanup() {
  rm -rf -- "$staging"
  rm -rf -- "$park_packages"
  rm -f -- "$current_tmp"
  if [[ -n "$bin_tmp" ]]; then
    rm -f -- "$bin_tmp"
  fi
}
trap cleanup EXIT

{
  printf '\n==== %s install %s (%s)\n' "$(date -u '+%Y-%m-%dT%H:%M:%SZ')" "$version" "$short_sha"
} >> "$log" || fail "cannot write $log"

# True when the log from line $1 on shows a restore of a Sy11a package refused by the feed (NU1301, 401).
private_feed_refused() {
  local section
  section="$(tail -n "+$1" -- "$log" 2>/dev/null)" || return 1
  [[ "$section" == *"Sy11a."* && ("$section" == *NU1301* || "$section" == *401*) ]]
}

# Runs a command with its output appended to the log; on failure: FAIL with the log tail.
logged() {
  local what="$1"
  shift
  printf '\n---- %s\n' "$what" >> "$log"
  local start
  start="$(($(wc -l < "$log") + 1))"
  if ! "$@" >> "$log" 2>&1; then
    if [[ "$what" == "dotnet restore"* ]] && private_feed_refused "$start"; then
      printf '   FAIL  %s\n' \
        "Sy11a.Analyzers $analyzers_version could not be restored from the private feed github (nuget.config)"
      # The URL of the source github of the repository's nuget.config; the hint writes the user's config only.
      local feed_url
      feed_url="$(sed -n 's/.*<add key="github" value="\([^"]*\)".*/\1/p' nuget.config 2>/dev/null | head -n 1)"
      feed_url="${feed_url:-<url of the source github in nuget.config>}"
      indent << WAYS_OUT
(a) authenticate the feed for this user (the user's NuGet config, not the repository's nuget.config):
    dotnet nuget add source $feed_url --name github --username <user> --password <token with read:packages> --store-password-in-clear-text --configfile "\$HOME/.nuget/NuGet/NuGet.Config"
      (if the source github already exists there: dotnet nuget update source github --username <user> --password <token with read:packages> --store-password-in-clear-text --configfile "\$HOME/.nuget/NuGet/NuGet.Config")
(b) or put the package folder into the global packages folder, copied from a machine that has it:
    $analyzers_dir/
log: $log
WAYS_OUT
      exit 1
    fi
    printf '   FAIL  %s (log: %s)\n' "$what" "$log"
    tail -n 20 -- "$log" | indent
    exit 1
  fi
}

rm -rf -- "$staging"

# As release.sh: the locked restore first, without -r (the lock file holds linux-x64 because
# Uicheck.csproj declares it), then a build with no stale output, and the publish of that build.
logged "dotnet restore --locked-mode" \
  dotnet restore src/Uicheck/Uicheck.csproj --locked-mode
ok "restore (locked)"

build_properties=(
  -c Release
  -r linux-x64
  --self-contained false
  -p:Version="$base_version"
  -p:ContinuousIntegrationBuild=true
  -p:SatelliteResourceLanguages=en
)
logged "dotnet build" \
  dotnet build src/Uicheck/Uicheck.csproj --no-restore --no-incremental "${build_properties[@]}"
ok "build Release linux-x64"
logged "dotnet publish" \
  dotnet publish src/Uicheck/Uicheck.csproj --no-build "${build_properties[@]}" -o "$staging"
find "$staging" -type f \( -name '*.pdb' -o -name '*.xml' \) -delete ||
  fail "cannot delete the *.pdb and *.xml files of $staging"
if [[ ! -x "$staging/uicheck" ]]; then
  fail "the publish wrote no executable uicheck (log: $log)"
fi

rm -rf -- "$version_dir"
mv -T -- "$staging" "$version_dir" || fail "cannot move the build to $version_dir"
ok "published $version_dir"

# ---------------------------------------------------------------- 4. link

step "Link"

ln -sfn -- "$version_dir" "$current_tmp" || fail "cannot create $current_tmp"
mv -T -- "$current_tmp" "$prefix/current" || fail "cannot replace $prefix/current"
ok "$prefix/current -> $version_dir"

if [[ -e "$bin_dir" && ! -d "$bin_dir" ]]; then
  fail "the bin-dir is not a directory: $bin_dir"
fi
mkdir -p -- "$bin_dir" || fail "cannot create $bin_dir"
bin_tmp="$bin_dir/.uicheck-$$"
ln -sfn -- "$prefix/current/uicheck" "$bin_tmp" || fail "cannot create $bin_tmp"
mv -T -- "$bin_tmp" "$uicheck" || fail "cannot replace $uicheck"
bin_tmp=""
ok "$uicheck -> $prefix/current/uicheck"

case ":${PATH:-}:" in
  *":$bin_dir:"*) ok "$bin_dir is on the PATH" ;;
  *)
    warn "$bin_dir is not on the PATH; add to your shell profile:"
    printf '         export PATH="%s:$PATH"\n' "$bin_dir"
    ;;
esac

if ! version_out="$("$uicheck" --version 2>&1)"; then
  printf '   FAIL  %s\n' "$uicheck --version failed"
  printf '%s\n' "$version_out" | tail -n 20 | indent
  exit 1
fi
ok "uicheck --version: $(printf '%s\n' "$version_out" | head -n 1)"

# ---------------------------------------------------------------- 5. browsers

step "Browsers"

if [[ $skip_browsers -eq 1 ]]; then
  ok "skipped (--skip-browsers)"
else
  if ! browsers_out="$("$uicheck" install-browsers 2>&1)"; then
    printf '   FAIL  %s\n' "uicheck install-browsers failed:"
    printf '%s\n' "$browsers_out" | tail -n 20 | indent
    exit 1
  fi
  ok "uicheck install-browsers"
fi

# ---------------------------------------------------------------- 6. skill

step "Skill"

if [[ -z "$agent" ]]; then
  if command -v opencode > /dev/null 2>&1; then
    agent="both"
  else
    agent="claude"
  fi
fi
agents=()
case "$agent" in
  claude) agents=(claude) ;;
  opencode) agents=(opencode) ;;
  both) agents=(claude opencode) ;;
  none) ;;
esac

if [[ ${#agents[@]} -eq 0 ]]; then
  ok "skipped (--agent none)"
else
  for one in "${agents[@]}"; do
    if skill_out="$("$uicheck" skill install "--$one" 2>&1)"; then
      ok "$(printf '%s\n' "$skill_out" | head -n 1)"
    else
      case "$skill_out" in
        "skill not ours: "*)
          warn "$(printf '%s\n' "$skill_out" | head -n 1)"
          printf '         the operator decides: uicheck skill install --%s --force\n' "$one"
          ;;
        *)
          printf '   FAIL  %s\n' "uicheck skill install --$one failed:"
          printf '%s\n' "$skill_out" | tail -n 20 | indent
          exit 1
          ;;
      esac
    fi
  done
fi

# ---------------------------------------------------------------- 7. park dir

if [[ $park_given -eq 1 ]]; then
  step "Park dir"

  logged "scripts/parked-template.sh" \
    sh "$repo_root/scripts/parked-template.sh" "$version" "$park_dir"
  mkdir -p -- "$park_dir/parked/pending" "$park_dir/packages" ||
    fail "cannot create $park_dir/parked/pending or $park_dir/packages"
  ok "template $version in $park_dir"

  logged "dotnet restore --locked-mode of Uicheck.Testing" \
    dotnet restore src/Uicheck.Testing/Uicheck.Testing.csproj --locked-mode
  pack_properties=(
    -c Release
    -p:Version="$base_version"
    -p:ContinuousIntegrationBuild=true
    -p:SatelliteResourceLanguages=en
  )
  logged "dotnet build of Uicheck.Testing" \
    dotnet build src/Uicheck.Testing/Uicheck.Testing.csproj --no-restore --no-incremental "${pack_properties[@]}"
  find "$park_dir/packages" -maxdepth 1 -type f -name 'Uicheck.Testing.*.nupkg' -delete ||
    fail "cannot remove the older packages of $park_dir/packages"
  logged "dotnet pack of Uicheck.Testing" \
    dotnet pack src/Uicheck.Testing/Uicheck.Testing.csproj --no-restore --no-build "${pack_properties[@]}" \
    -p:PackageVersion="$version" -o "$park_dir/packages"
  if [[ ! -f "$park_dir/packages/Uicheck.Testing.$version.nupkg" ]]; then
    fail "dotnet pack wrote no Uicheck.Testing.$version.nupkg (log: $log)"
  fi
  ok "packages/Uicheck.Testing.$version.nupkg"

  # uicheck run refuses a park dir without packages.lock.json; the first restore writes it. The old lock and
  # obj/ go first (the lock holds the content hash of the package, which a reinstall may change), and the
  # restore reads an empty global packages folder, so that no cached Uicheck.Testing of the same version wins
  # over packages/.
  rm -f -- "$park_dir/packages.lock.json" || fail "cannot remove $park_dir/packages.lock.json"
  rm -rf -- "$park_dir/obj" || fail "cannot remove $park_dir/obj"
  rm -rf -- "$park_packages"
  mkdir -p -- "$park_packages" || fail "cannot create $park_packages"
  # Not named "dotnet restore ...": logged would read a refused restore as the private feed hint of Sy11a.
  logged "first restore of $park_dir/Parked.csproj" \
    env NUGET_PACKAGES="$park_packages" \
    dotnet restore "$park_dir/Parked.csproj" --configfile "$park_dir/nuget.config"
  lock_entry=""
  if [[ -f "$park_dir/packages.lock.json" ]]; then
    lock_entry="$(grep -A 3 -F '"Uicheck.Testing": {' -- "$park_dir/packages.lock.json" || true)"
  fi
  if [[ "$lock_entry" != *"\"resolved\": \"$version\""* ]]; then
    fail "the restore of $park_dir wrote no packages.lock.json for Uicheck.Testing $version (log: $log)"
  fi
  rm -rf -- "$park_dir/obj" || fail "cannot remove $park_dir/obj"
  rm -rf -- "$park_packages"
  ok "packages.lock.json"

  if [[ "$(git -C "$park_dir" rev-parse --is-inside-work-tree 2>/dev/null || true)" == "true" ]]; then
    if [[ -n "$(git -C "$park_dir" remote 2>/dev/null || true)" ]]; then
      warn "$park_dir is inside a git work tree with a remote: uicheck park refuses it"
    fi
  fi

  json_dir="${park_dir//\\/\\\\}"
  json_dir="${json_dir//\"/\\\"}"
  ok "put into sites.json:"
  printf '         "parkDir": "%s"\n' "$json_dir"
fi

# ---------------------------------------------------------------- 8. sites

step "Sites"

config_dir=""
if [[ -n "${UICHECK_CONFIG_DIR:-}" ]]; then
  config_dir="$UICHECK_CONFIG_DIR"
elif [[ -n "${XDG_CONFIG_HOME:-}" && "${XDG_CONFIG_HOME}" == /* ]]; then
  config_dir="$XDG_CONFIG_HOME/uicheck"
elif [[ -n "$home" ]]; then
  config_dir="$home/.config/uicheck"
fi

if [[ -z "$config_dir" ]]; then
  warn "no config dir: set UICHECK_CONFIG_DIR (HOME is unset, empty or relative)"
elif [[ -f "$config_dir/sites.json" ]]; then
  ok "sites.json $config_dir/sites.json"
else
  warn "no sites.json: $config_dir/sites.json"
  printf '         a minimal example (layer and parkDir are optional):\n'
  indent << 'EXAMPLE'
{
  "sites": {
    "erp": {
      "baseUrl": "https://erp.example.com/",
      "loginProbe": { "url": "/", "selector": "#user-menu" },
      "layer": "acuui",
      "parkDir": "/abs/path/outside/any/git/repo"
    }
  }
}
EXAMPLE
fi

# ---------------------------------------------------------------- 9. done

step "Done"
printf '   1. write %s if it is missing\n' "${config_dir:-<config-dir>}/sites.json"
printf '   2. the OPERATOR runs: uicheck login <site>   (headed browser; an agent never runs it)\n'
printf '   3. check: uicheck login <site> --check\n'
printf '   4. check: uicheck --site <site> ping\n'
