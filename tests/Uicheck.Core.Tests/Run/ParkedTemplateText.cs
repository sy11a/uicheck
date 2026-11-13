namespace Uicheck.Core.Tests.Run;

// The five files of the template of a parkDir as literal text, equal to what the generator of the release writes for a
// version (the large test ParkProjectTemplateTests compares the two, so they cannot drift apart). The small tests of
// the guard build a good parkDir from it and change one thing at a time. This file is compiled into Uicheck.Host.Tests
// too.
internal static class ParkedTemplateText
{
    // The five files, in ordinal order.
    public static readonly string[] FileNames =
        ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "Parked.csproj", "nuget.config"];

    // The text of one file of the template for the package version (x.y.z or x.y.z-dirty).
    public static string Text(string name, string version)
    {
        string text = name switch
        {
            "Parked.csproj" => ParkedCsproj,
            "Directory.Build.props" => StopFile(name),
            "Directory.Build.targets" => StopFile(name),
            "Directory.Packages.props" => PackagesProps.Replace("{version}", version, StringComparison.Ordinal),
            "nuget.config" => NuGetConfig,
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "not a file of the template"),
        };
        return text.ReplaceLineEndings("\n");
    }

    private static string StopFile(string name) =>
        "<!-- Stops the upward search of MSBuild: no " + name + " of a parent folder adds anything to Parked.csproj. -->\n<Project />\n";

    private const string ParkedCsproj = """
        <Project Sdk="Microsoft.NET.Sdk">

          <!-- uicheck run refuses a parkDir without packages.lock.json, which the first restore writes: run dotnet restore here once, keep packages.lock.json beside this file, then uicheck run. A Uicheck.Testing of the same version already in the global packages folder (~/.nuget/packages/uicheck.testing/<version>) wins over packages/: delete that folder before a restore of a rebuilt package of the same version (a -dirty test build). -->

          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <IsPackable>false</IsPackable>
            <!-- The lock file does not exist before the first restore, which writes it (even in locked mode, which only checks a lock file that exists): restore once, keep packages.lock.json beside this file, then restore with locked mode. -->
            <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
            <!-- The accepted tests only: parked/*.cs, not recursive, so parked/pending/ (what uicheck park wrote and
                 nobody has accepted yet, decision 0002 B8) is never compiled; no default item (None,
                 EmbeddedResource) either. -->
            <EnableDefaultItems>false</EnableDefaultItems>
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
          </PropertyGroup>

          <ItemGroup>
            <Compile Include="parked/*.cs" />
          </ItemGroup>

          <ItemGroup>
            <PackageReference Include="NUnit" />
            <!-- The test host is this project's, never Uicheck.Testing's: the package keeps both private, so they
                 are referenced here, at the pins of Directory.Packages.props. -->
            <PackageReference Include="NUnit3TestAdapter" />
            <PackageReference Include="Microsoft.NET.Test.Sdk" />
            <PackageReference Include="Uicheck.Testing" />
          </ItemGroup>


        </Project>

        """;

    private const string PackagesProps = """
        <Project>

          <!-- The pins of uicheck {version}: the packages a parked test uses, and Uicheck.Testing from the folder
               feed of nuget.config. -->
          <PropertyGroup>
            <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
            <CentralPackageVersionOverrideEnabled>false</CentralPackageVersionOverrideEnabled>
            <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>
          </PropertyGroup>

          <ItemGroup>
            <PackageVersion Include="Uicheck.Testing" Version="[{version}]" />
            <PackageVersion Include="Microsoft.Playwright" Version="[1.64.1]" />
            <PackageVersion Include="Microsoft.Playwright.NUnit" Version="[1.64.1]" />
            <PackageVersion Include="NUnit" Version="[4.6.1]" />
            <PackageVersion Include="NUnit3TestAdapter" Version="[6.3.1]" />
            <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="[18.12.0]" />
          </ItemGroup>

        </Project>

        """;

    private const string NuGetConfig = """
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

        """;
}
