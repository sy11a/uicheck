#!/bin/sh
# The one generation of parked-template/, the project of a parkDir (decision 0002 B11):
#
#   sh scripts/parked-template.sh <v> <out-dir>
#
# <v> is the package version of the release (x.y.z or x.y.z-dirty). The script creates
# <out-dir> if needed and writes exactly five files into it, from the repository it lives in:
#   Parked.csproj             tests/Uicheck.Parked.Template/Uicheck.Parked.Template.csproj
#                             without the lines between its "in-repo" markers (the project
#                             reference to Uicheck.Testing and the settings of the repository
#                             build), with its "shipped:" lines uncommented (the package
#                             reference to Uicheck.Testing);
#   Directory.Build.props     each an empty <Project /> with a comment: they stop the
#   Directory.Build.targets   upward search of MSBuild, so no file of a parent folder adds
#                             anything to the project;
#   Directory.Packages.props  the exact pins of Directory.Packages.props for the packages a
#                             parked test uses, and Uicheck.Testing at [<v>];
#   nuget.config              <clear /> of the sources, the folder feed packages/ beside it
#                             and nuget.org; <clear /> of the mappings, then Uicheck.Testing
#                             from the folder alone and every other package from nuget.org.
#
# scripts/release.sh ships its output in the zip; scripts/verify-release.sh runs it again
# and compares each shipped file byte for byte. Unpaired markers, a marker or a "shipped:"
# left in the output, or a missing exact pin stop it (exit 1).

set -eu

die() {
  printf 'parked-template: %s\n' "$1" >&2
  exit 1
}

if [ "$#" -ne 2 ]; then
  die "usage: scripts/parked-template.sh <x.y.z>[-dirty] <out-dir>"
fi
package_version="$1"
out="$2"

newline='
'
case "$package_version" in
  *"$newline"*) die "the version must be x.y.z or x.y.z-dirty" ;;
esac
printf '%s\n' "$package_version" | grep -qxE '[0-9]+\.[0-9]+\.[0-9]+(-dirty)?' ||
  die "the version must be x.y.z or x.y.z-dirty: $package_version"

repo_root="$(cd -- "$(dirname -- "$0")/.." && pwd)"
source_csproj="$repo_root/tests/Uicheck.Parked.Template/Uicheck.Parked.Template.csproj"
packages_props="$repo_root/Directory.Packages.props"
begin='<!-- in-repo: begin -->'
end='<!-- in-repo: end -->'

[ -f "$source_csproj" ] || die "no such file: $source_csproj"
[ -f "$packages_props" ] || die "no such file: $packages_props"
mkdir -p -- "$out" || die "cannot create $out"

# Parked.csproj. The markers stand in pairs: as many begin as end markers, and none left
# after the deletion (an end before its begin stays; a begin with no end deletes to the end
# of the file, and then an end marker elsewhere has no begin and stays).
begins="$(grep -cF -- "$begin" "$source_csproj" || true)"
ends="$(grep -cF -- "$end" "$source_csproj" || true)"
if [ "$begins" = 0 ] || [ "$begins" != "$ends" ]; then
  die "$source_csproj has unpaired in-repo markers ($begins begin, $ends end)"
fi
sed -e "/$begin/,/$end/d" \
  -e 's|^\( *\)<!-- shipped: \(.*\) -->$|\1\2|' \
  -- "$source_csproj" > "$out/Parked.csproj" ||
  die "cannot write $out/Parked.csproj"
if grep -qE 'in-repo|shipped:' "$out/Parked.csproj"; then
  die "$source_csproj: a marker or a shipped: line is left after the generation (unpaired markers?)"
fi
if [ "$(sed -n '$p' "$out/Parked.csproj")" != '</Project>' ]; then
  die "$source_csproj: the generated Parked.csproj does not end with </Project>"
fi

# The exact pin [x.y.z] of a package in Directory.Packages.props, into $pin (not a command
# substitution, so that die stops the script).
pin=""
pin_of() {
  pin="$(sed -n "s|^ *<PackageVersion Include=\"$1\" Version=\"\(\[[^\"]*\]\)\" */>.*|\1|p" "$packages_props")"
  case "$pin" in
    *"$newline"*) die "Directory.Packages.props pins $1 more than once" ;;
  esac
  printf '%s\n' "$pin" | grep -qxE '\[[0-9]+\.[0-9]+\.[0-9]+\]' ||
    die "Directory.Packages.props has no exact pin of $1"
}

{
  printf '<Project>\n\n'
  printf '  <!-- The pins of uicheck %s: the packages a parked test uses, and Uicheck.Testing from the folder\n' "$package_version"
  printf '       feed of nuget.config. -->\n'
  printf '  <PropertyGroup>\n'
  printf '    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>\n'
  printf '    <CentralPackageVersionOverrideEnabled>false</CentralPackageVersionOverrideEnabled>\n'
  printf '    <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>\n'
  printf '  </PropertyGroup>\n\n'
  printf '  <ItemGroup>\n'
  printf '    <PackageVersion Include="Uicheck.Testing" Version="[%s]" />\n' "$package_version"
  for id in Microsoft.Playwright Microsoft.Playwright.NUnit NUnit NUnit3TestAdapter Microsoft.NET.Test.Sdk; do
    pin_of "$id"
    printf '    <PackageVersion Include="%s" Version="%s" />\n' "$id" "$pin"
  done
  printf '  </ItemGroup>\n\n'
  printf '</Project>\n'
} > "$out/Directory.Packages.props"

cat > "$out/nuget.config" << 'CONFIG'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <!-- Uicheck.Testing comes from the folder packages/ beside this file (copy the .nupkg of the release
       there) and from nowhere else; every other package from nuget.org. -->
  <packageSources>
    <clear />
    <add key="uicheck" value="packages" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
  </packageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="uicheck">
      <package pattern="Uicheck.Testing" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
CONFIG

for stop_file in Directory.Build.props Directory.Build.targets; do
  {
    printf '<!-- Stops the upward search of MSBuild: no %s of a parent folder adds anything to Parked.csproj. -->\n' "$stop_file"
    printf '<Project />\n'
  } > "$out/$stop_file"
done
