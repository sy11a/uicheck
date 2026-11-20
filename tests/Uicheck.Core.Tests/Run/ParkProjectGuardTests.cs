using System.Text;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// The guard of the test project of a parkDir (M3): a good parkDir passes; each case changes ONE thing in it and the
// guard refuses with its fixed reason, the usage code, and no value, name or path of the operator. Every changed
// value or name holds GoodParkDir.Marker, and no refusal may hold it.
public sealed class ParkProjectGuardTests : IDisposable
{
    private const string Csproj = "Parked.csproj";
    private const string Props = "Directory.Build.props";
    private const string Targets = "Directory.Build.targets";
    private const string Packages = "Directory.Packages.props";
    private const string Config = "nuget.config";
    private const string Lock = "packages.lock.json";

    // The end of the project file: an element is added before it.
    private const string End = "\n</Project>";

    private const long MB = 1024 * 1024;

    private readonly GoodParkDir _park = new();

    public void Dispose() => _park.Dispose();

    // --- the good parkDir ---

    [Fact]
    public void Check_TheGoodParkDir_PassesWithBothOverloads()
    {
        Assert.Null(_park.Check());
        Assert.Null(ParkProjectGuard.Check(_park.ParkDir));
        Assert.Null(ParkProjectGuard.Check(_park.ParkDir + Path.DirectorySeparatorChar));
    }

    [Fact]
    public void Check_WhatTheCopyDoesNotTake_IsNotLookedAt()
    {
        // obj, bin, pending, dot files, other files of parked/, sub-folders: none is refused (none is copied).
        _park.Write("obj/project.assets.json", "{}");
        _park.Write("obj/Parked.csproj.nuget.g.targets", "<Project><Target Name=\"X\" /></Project>");
        _park.Write("bin/x.dll", "x");
        _park.Write("parked/pending/Pending.cs", "#error never compiled");
        _park.Write("parked/pending/Other.csproj", "<Project />");
        _park.Write("parked/notes.txt", "x");
        _park.Write("parked/.hidden.cs", "x");
        _park.Write("parked/sub/Deep.cs", "x");
        _park.Write(".editorconfig", "root = true");
        _park.Write("README.md", "x");
        _park.Write("packages/readme.txt", "x");
        _park.Write("packages/sub/Deep.nupkg", "x");

        Assert.Null(_park.Check());
    }

    [Fact]
    public void Check_NoParkedFolder_Passes()
    {
        Directory.Delete(_park.PathOf("parked"), recursive: true);

        Assert.Null(_park.Check());
    }

    [Fact]
    public void Check_NoProjectFile_IsNoTestProject()
    {
        _park.Delete(Csproj);

        Answer? answer = _park.Check();

        Assert.NotNull(answer);
        Assert.Equal("no test project in parkDir", answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
    }

    [Fact]
    public void Check_OnlyAProjectFileInAnotherCase_IsNoTestProject()
    {
        File.Move(_park.PathOf(Csproj), _park.PathOf("parked.csproj"));

        Assert.Equal("no test project in parkDir", _park.Check()?.Line);
    }

    [Fact]
    public void Check_ARelativeOrMissingParkDir_CannotBeLookedAt()
    {
        Assert.Equal("test project refused: could not be looked at", ParkProjectGuard.Check("park")?.Line);
        Assert.Equal(
            "test project refused: could not be looked at",
            ParkProjectGuard.Check(Path.Combine(_park.Root, "not-there"))?.Line);
    }

    // --- elements of the project file ---

    [Theory]
    [InlineData("<Target Name=\"PlantedMarker\"><Exec Command=\"PlantedMarker\" /></Target>", "element Target")]
    [InlineData("<Target Name=\"PlantedMarker\" BeforeTargets=\"Build\" />", "element Target")]
    [InlineData("<Import Project=\"PlantedMarker.props\" />", "element Import")]
    [InlineData("<ImportGroup><Import Project=\"PlantedMarker.props\" /></ImportGroup>", "element ImportGroup")]
    [InlineData("<UsingTask TaskName=\"PlantedMarker\" AssemblyFile=\"PlantedMarker.dll\" />", "element UsingTask")]
    [InlineData("<Exec Command=\"PlantedMarker\" />", "element Exec")]
    [InlineData("<Choose><When Condition=\"true\"><PropertyGroup><PlantedMarker>x</PlantedMarker></PropertyGroup></When></Choose>", "element Choose")]
    [InlineData("<ItemDefinitionGroup><Compile><PlantedMarker>x</PlantedMarker></Compile></ItemDefinitionGroup>", "element ItemDefinitionGroup")]
    [InlineData("<ProjectExtensions><PlantedMarker /></ProjectExtensions>", "element ProjectExtensions")]
    [InlineData("<Sdk Name=\"PlantedMarker.Sdk\" />", "element Sdk")]
    [InlineData("<Sdk Name=\"Microsoft.NET.Sdk\" />", "element Sdk")]
    [InlineData("<PlantedMarkerNameThatNoListHoldsAtAllXyz />", "unknown element")]
    [InlineData("<propertygroup><Nullable>enable</Nullable></propertygroup>", "unknown element")]
    [InlineData("<PropertyGroup><PreBuildEvent>PlantedMarker</PreBuildEvent></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><PostBuildEvent>PlantedMarker</PostBuildEvent></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><CustomBeforeMicrosoftCommonTargets>PlantedMarker</CustomBeforeMicrosoftCommonTargets></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><CustomAfterMicrosoftCommonTargets>PlantedMarker</CustomAfterMicrosoftCommonTargets></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><MSBuildProjectExtensionsPath>PlantedMarker</MSBuildProjectExtensionsPath></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><OutputPath>PlantedMarker</OutputPath></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><BaseIntermediateOutputPath>PlantedMarker</BaseIntermediateOutputPath></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><RestorePackagesPath>PlantedMarker</RestorePackagesPath></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><RestoreSources>PlantedMarker</RestoreSources></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><RunSettingsFilePath>PlantedMarker</RunSettingsFilePath></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><nullable>enable</nullable></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><TARGETFRAMEWORK>net10.0</TARGETFRAMEWORK></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><Enabledefaultitems>true</Enabledefaultitems></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><Nullable><PlantedMarker /></Nullable></PropertyGroup>", "unknown element")]
    [InlineData("<PropertyGroup><Nullable><Target /></Nullable></PropertyGroup>", "element Target")]
    [InlineData("<PropertyGroup><Exec Command=\"PlantedMarker\" /></PropertyGroup>", "element Exec")]
    [InlineData("<PropertyGroup>PlantedMarker</PropertyGroup>", "not plain XML")]
    [InlineData("<ItemGroup>PlantedMarker</ItemGroup>", "not plain XML")]
    [InlineData("<ItemGroup><Compile Include=\"parked/*.cs\" /></ItemGroup>", "two Compile items")]
    [InlineData("<ItemGroup><Compile Remove=\"parked/PlantedMarker.cs\" /></ItemGroup>", "attribute Remove")]
    [InlineData("<ItemGroup><Compile Update=\"parked/PlantedMarker.cs\" /></ItemGroup>", "attribute Update")]
    [InlineData("<ItemGroup><Analyzer Include=\"PlantedMarker.dll\" /></ItemGroup>", "unknown element")]
    [InlineData("<ItemGroup><Reference Include=\"PlantedMarker.dll\" /></ItemGroup>", "element Reference")]
    [InlineData("<ItemGroup><ProjectReference Include=\"PlantedMarker.csproj\" /></ItemGroup>", "element ProjectReference")]
    [InlineData("<ItemGroup><None Include=\"PlantedMarker\" /></ItemGroup>", "element None")]
    [InlineData("<ItemGroup><EmbeddedResource Include=\"PlantedMarker\" /></ItemGroup>", "element EmbeddedResource")]
    [InlineData("<ItemGroup><Content Include=\"PlantedMarker\" /></ItemGroup>", "element Content")]
    [InlineData("<ItemGroup><GlobalPackageReference Include=\"PlantedMarker\" /></ItemGroup>", "unknown element")]
    [InlineData("<ItemGroup><PackageDownload Include=\"PlantedMarker\" Version=\"[1.0.0]\" /></ItemGroup>", "unknown element")]
    [InlineData("<ItemGroup><AssemblyAttribute Include=\"PlantedMarker\" /></ItemGroup>", "unknown element")]
    [InlineData("<ItemGroup><PlantedMarkerNameThatNoListHoldsAtAllXyz Include=\"x\" /></ItemGroup>", "unknown element")]
    [InlineData("<ItemGroup><PackageReference Include=\"PlantedMarker\" Version=\"1.0.0\" /></ItemGroup>", "attribute Version")]
    [InlineData("<ItemGroup><PackageReference Include=\"PlantedMarker\" VersionOverride=\"1.0.0\" /></ItemGroup>", "unknown attribute")]
    [InlineData("<ItemGroup><PackageReference Include=\"PlantedMarker\"><Version>1.0.0</Version></PackageReference></ItemGroup>", "element Version")]
    [InlineData("<ItemGroup><PackageReference Include=\"PlantedMarker\"><PlantedMarkerNameThatNoListHoldsAtAllXyz>x</PlantedMarkerNameThatNoListHoldsAtAllXyz></PackageReference></ItemGroup>", "unknown element")]
    [InlineData("<ItemGroup><PackageReference Include=\"PlantedMarker\">x</PackageReference></ItemGroup>", "not plain XML")]
    [InlineData("<ItemGroup><PackageReference Include=\"PlantedMarker\" Condition=\"true\" /></ItemGroup>", "attribute Condition")]
    [InlineData("<ItemGroup><PackageReference Include=\"PlantedMarker/x\" /></ItemGroup>", "value of PackageReference.Include")]
    [InlineData("<ItemGroup><PackageReference Include=\"$(PlantedMarker)\" /></ItemGroup>", "value of PackageReference.Include")]
    [InlineData("<ItemGroup><PackageReference Include=\"NUnit\" PrivateAssets=\"$(PlantedMarker)\" /></ItemGroup>", "value of PackageReference.PrivateAssets")]
    [InlineData("<ItemGroup><PackageVersion Include=\"PlantedMarker\" Version=\"*\" /></ItemGroup>", "value of PackageVersion.Version")]
    [InlineData("<ItemGroup><Using Include=\"PlantedMarker\" PlantedMarkerNameThatNoListHoldsAtAllXyz=\"x\" /></ItemGroup>", "unknown attribute")]
    [InlineData("<ItemGroup><Using Include=\"PlantedMarker;x\" /></ItemGroup>", "value of Using.Include")]
    public void Check_AnElementAddedToTheProjectFile_IsRefused(string element, string reason)
    {
        _park.Replace(Csproj, End, "\n  " + element + End);

        _park.AssertRefused(Csproj + ": " + reason);
    }

    // A package of nuget.org that is not one of the template brings its build/*.targets and its analyzers into the
    // build: MSBuild imports the first and the compiler runs the second. The project file is read first.
    [Fact]
    public void Check_AReferenceToAPackageOutsideTheTemplate_IsRefused()
    {
        _park.Replace(Csproj, "<PackageReference Include=\"NUnit\" />", "<PackageReference Include=\"NUnit\" />\n    <PackageReference Include=\"PlantedMarker.Build\" />");
        _park.Replace(Packages, "  </ItemGroup>", "    <PackageVersion Include=\"PlantedMarker.Build\" Version=\"[1.0.0]\" />\n  </ItemGroup>");

        _park.AssertRefused(Csproj + ": package not in the template");
    }

    // --- the packages of the template, and no other ---

    [Theory]
    [InlineData("NUnit", "nunit")]
    [InlineData("NUnit3TestAdapter", "NUNIT3TESTADAPTER")]
    [InlineData("Microsoft.NET.Test.Sdk", "microsoft.net.test.sdk")]
    [InlineData("Uicheck.Testing", "uicheck.Testing")]
    public void Check_AReferenceOfTheTemplateInAnotherCase_Passes(string id, string other)
    {
        _park.Replace(Csproj, "<PackageReference Include=\"" + id + "\" />", "<PackageReference Include=\"" + other + "\" />");

        Assert.Null(_park.Check());
    }

    [Theory]
    [InlineData("Uicheck.Testing", "UICHECK.TESTING")]
    [InlineData("Microsoft.Playwright", "microsoft.playwright")]
    [InlineData("Microsoft.Playwright.NUnit", "Microsoft.Playwright.nunit")]
    [InlineData("NUnit", "nUnit")]
    [InlineData("NUnit3TestAdapter", "nunit3testadapter")]
    [InlineData("Microsoft.NET.Test.Sdk", "MICROSOFT.NET.TEST.SDK")]
    public void Check_APinOfTheTemplateInAnotherCase_Passes(string id, string other)
    {
        _park.Replace(Packages, "<PackageVersion Include=\"" + id + "\" ", "<PackageVersion Include=\"" + other + "\" ");

        Assert.Null(_park.Check());
    }

    [Theory]
    [InlineData("NUnit")]
    [InlineData("nunit")]
    [InlineData("NUnit3TestAdapter")]
    [InlineData("Microsoft.NET.Test.Sdk")]
    [InlineData("UICHECK.TESTING")]
    public void Check_AReferenceOfTheTemplateTwice_IsRefused(string id)
    {
        _park.Replace(Csproj, "    <PackageReference Include=\"Uicheck.Testing\" />\n", "    <PackageReference Include=\"Uicheck.Testing\" />\n    <PackageReference Include=\"" + id + "\" />\n");

        _park.AssertRefused(Csproj + ": package not in the template");
    }

    [Fact]
    public void Check_AReferenceTwiceInTwoItemGroups_IsRefused()
    {
        _park.Replace(Csproj, End, "\n  <ItemGroup>\n    <PackageReference Include=\"nunit\" />\n  </ItemGroup>" + End);

        _park.AssertRefused(Csproj + ": package not in the template");
    }

    [Theory]
    [InlineData("Uicheck.Testing")]
    [InlineData("Microsoft.Playwright")]
    [InlineData("microsoft.playwright.nunit")]
    [InlineData("NUnit")]
    [InlineData("NUnit3TestAdapter")]
    [InlineData("Microsoft.NET.Test.Sdk")]
    public void Check_APinOfTheTemplateTwice_IsRefused(string id)
    {
        _park.Replace(Packages, "  </ItemGroup>", "    <PackageVersion Include=\"" + id + "\" Version=\"[1.0.0]\" />\n  </ItemGroup>");

        _park.AssertRefused(Packages + ": package not in the template");
    }

    [Theory]
    [InlineData("Newtonsoft.Json")]
    [InlineData("NUnit3TestAdapter.Extra")]
    [InlineData("NUnit.Extra")]
    [InlineData("Uicheck.Testing.Extra")]
    [InlineData("Microsoft.Playwright")]
    [InlineData("Microsoft.Playwright.NUnit")]
    public void Check_AReferenceOutsideTheTemplate_IsRefused(string id)
    {
        // The two Playwright packages are pinned (they come with Uicheck.Testing) but never referenced.
        _park.Replace(Csproj, "    <PackageReference Include=\"Uicheck.Testing\" />\n", "    <PackageReference Include=\"Uicheck.Testing\" />\n    <PackageReference Include=\"" + id + "\" />\n");

        _park.AssertRefused(Csproj + ": package not in the template");
    }

    [Theory]
    [InlineData("Newtonsoft.Json")]
    [InlineData("NUnit3TestAdapter.Extra")]
    [InlineData("Microsoft.Playwright.Extra")]
    public void Check_APinOutsideTheTemplate_IsRefused(string id)
    {
        _park.Replace(Packages, "  </ItemGroup>", "    <PackageVersion Include=\"" + id + "\" Version=\"[13.0.3]\" />\n  </ItemGroup>");

        _park.AssertRefused(Packages + ": package not in the template");
    }

    [Theory]
    [InlineData(Props)]
    [InlineData(Targets)]
    public void Check_AReferenceOutsideTheTemplateInAStopFile_IsRefused(string file)
    {
        _park.Replace(file, "<Project />", "<Project><ItemGroup><PackageReference Include=\"Newtonsoft.Json\" /></ItemGroup></Project>");

        _park.AssertRefused(file + ": package not in the template");
    }

    // --- the pins: one exact version ---

    [Theory]
    [InlineData("[1.2.3]")]
    [InlineData("[1.2.3-dirty]")]
    [InlineData("[10.20.30-beta.1]")]
    public void Check_AnExactPin_Passes(string version)
    {
        _park.Replace(Packages, "Version=\"[4.6.1]\"", "Version=\"" + version + "\"");

        Assert.Null(_park.Check());
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("[1.2.3,)")]
    [InlineData("(1.0,2.0)")]
    [InlineData("1.*")]
    [InlineData("[1.2.*]")]
    [InlineData("[1.2.3, 1.2.3]")]
    [InlineData("[1.2.3,1.2.3]")]
    [InlineData("")]
    [InlineData("[ 1.2.3]")]
    [InlineData("[1.2.3 ]")]
    [InlineData(" [1.2.3]")]
    [InlineData("[1.2.3] ")]
    [InlineData("[ 1.2.3 ]")]
    [InlineData("[1.2]")]
    [InlineData("[1.2.3.4]")]
    [InlineData("[1..3]")]
    [InlineData("[1.2.3-]")]
    [InlineData("[1.2.3+build]")]
    [InlineData("[1.2.3-a+b]")]
    [InlineData("[1.2.3-*]")]
    [InlineData("[1.2.3-a;b]")]
    [InlineData("[1.2.3]]")]
    [InlineData("[[1.2.3]")]
    [InlineData("[a.b.c]")]
    [InlineData("[1.2.3-PlantedMarker$(x)]")]
    public void Check_APinThatIsNotOneExactVersion_IsRefused(string version)
    {
        _park.Replace(Packages, "Version=\"[4.6.1]\"", "Version=\"" + version + "\"");

        _park.AssertRefused(Packages + ": value of PackageVersion.Version");
    }

    // --- values of the properties ---

    [Theory]
    [InlineData("$(PlantedMarker)")]
    [InlineData("@(PlantedMarker)")]
    [InlineData("%(PlantedMarker)")]
    [InlineData("enable;PlantedMarker")]
    [InlineData("PlantedMarker/x")]
    [InlineData("PlantedMarker\\x")]
    [InlineData("$([System.IO.File]::ReadAllText('PlantedMarker'))")]
    [InlineData("$([MSBuild]::Add(1, 2))PlantedMarker")]
    [InlineData("enable PlantedMarker")]
    [InlineData("PlantedMarker0123456789012345678901234567890123456789012345678901")]
    public void Check_AFreePropertyWithAnotherValue_IsRefused(string value)
    {
        _park.Replace(Csproj, "<Nullable>enable</Nullable>", "<Nullable>" + System.Security.SecurityElement.Escape(value) + "</Nullable>");

        _park.AssertRefused(Csproj + ": value of Nullable");
    }

    [Theory]
    [InlineData("<TargetFramework>net10.0</TargetFramework>", "<TargetFramework>$(PlantedMarker)</TargetFramework>", "value of TargetFramework")]
    [InlineData("<TargetFramework>net10.0</TargetFramework>", "<TargetFramework>net10.0;PlantedMarker</TargetFramework>", "value of TargetFramework")]
    [InlineData("<TargetFramework>net10.0</TargetFramework>", "<TargetFramework>NET10.0</TargetFramework>", "value of TargetFramework")]
    [InlineData("<RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>", "<RestorePackagesWithLockFile>false</RestorePackagesWithLockFile>", "value of RestorePackagesWithLockFile")]
    [InlineData("<EnableDefaultItems>false</EnableDefaultItems>", "<EnableDefaultItems>true</EnableDefaultItems>", "value of EnableDefaultItems")]
    [InlineData("<EnableDefaultItems>false</EnableDefaultItems>", "<EnableDefaultItems>False</EnableDefaultItems>", "value of EnableDefaultItems")]
    [InlineData("<EnableDefaultItems>false</EnableDefaultItems>", "", "no EnableDefaultItems")]
    [InlineData("<EnableDefaultItems>false</EnableDefaultItems>", "<EnableDefaultItems>false</EnableDefaultItems><EnableDefaultItems>true</EnableDefaultItems>", "value of EnableDefaultItems")]
    [InlineData("<EnableDefaultCompileItems>false</EnableDefaultCompileItems>", "<EnableDefaultCompileItems>true</EnableDefaultCompileItems>", "value of EnableDefaultCompileItems")]
    [InlineData("<EnableDefaultCompileItems>false</EnableDefaultCompileItems>", "", "no EnableDefaultCompileItems")]
    [InlineData("<EnableDefaultCompileItems>false</EnableDefaultCompileItems>", "<EnableDefaultCompileItems>false</EnableDefaultCompileItems><EnableDefaultCompileItems>true</EnableDefaultCompileItems>", "value of EnableDefaultCompileItems")]
    [InlineData("<Nullable>enable</Nullable>", "<Nullable Condition=\"'$(PlantedMarker)' == ''\">enable</Nullable>", "attribute Condition")]
    [InlineData("<Nullable>enable</Nullable>", "<Nullable Label=\"PlantedMarker\">enable</Nullable>", "attribute Label")]
    [InlineData("<Nullable>enable</Nullable>", "<Nullable PlantedMarkerNameThatNoListHoldsAtAllXyz=\"x\">enable</Nullable>", "unknown attribute")]
    [InlineData("  <PropertyGroup>\n", "  <PropertyGroup Condition=\"PlantedMarker\">\n", "attribute Condition")]
    [InlineData("  <PropertyGroup>\n", "  <PropertyGroup Label=\"PlantedMarker\">\n", "attribute Label")]
    [InlineData("  <ItemGroup>\n    <Compile", "  <ItemGroup Condition=\"PlantedMarker\">\n    <Compile", "attribute Condition")]
    [InlineData("  <ItemGroup>\n    <Compile", "  <ItemGroup Label=\"PlantedMarker\">\n    <Compile", "attribute Label")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/*.cs\" Condition=\"PlantedMarker\" />", "attribute Condition")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/*.cs\" Label=\"PlantedMarker\" />", "attribute Label")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/*.cs\" Exclude=\"PlantedMarker\" />", "attribute Exclude")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/**/*.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"**/*.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"../PlantedMarker/*.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/*.cs;PlantedMarker.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"/PlantedMarker/*.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/pending/*.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/PlantedMarker.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"Parked/*.cs\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"$(PlantedMarker)\" />", "value of Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Update=\"parked/*.cs\" />", "attribute Update")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Remove=\"parked/*.cs\" />", "attribute Remove")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile />", "no Compile.Include")]
    [InlineData("<Compile Include=\"parked/*.cs\" />", "<Compile Include=\"parked/*.cs\"><Link>PlantedMarker</Link></Compile>", "unknown element")]
    [InlineData("    <Compile Include=\"parked/*.cs\" />\n", "", "no Compile item")]
    [InlineData("    <Compile Include=\"parked/*.cs\" />\n", "    <Compile Include=\"parked/*.cs\" />\n    <Compile Include=\"parked/*.cs\" />\n", "two Compile items")]
    [InlineData("<PackageReference Include=\"NUnit\" />", "<PackageReference Include=\"NUnit\" Version=\"PlantedMarker\" />", "attribute Version")]
    [InlineData("<PackageReference Include=\"NUnit\" />", "<PackageReference Include=\"NUnit\"><Version>4.6.1</Version></PackageReference>", "element Version")]
    [InlineData("<PackageReference Include=\"NUnit\" />", "<PackageReference Update=\"NUnit\" />", "attribute Update")]
    [InlineData("<PackageReference Include=\"NUnit\" />", "<PackageReference Include=\"NUnit\" GeneratePathProperty=\"true\" />", "unknown attribute")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"PlantedMarker.Sdk\">", "value of Project.Sdk")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk.Web\">", "value of Project.Sdk")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk;PlantedMarker.Sdk\">", "value of Project.Sdk")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk/1.0.0\">", "value of Project.Sdk")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"microsoft.net.sdk\">", "value of Project.Sdk")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project>", "no Project.Sdk")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project sdk=\"Microsoft.NET.Sdk\">", "unknown attribute")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" InitialTargets=\"PlantedMarker\">", "attribute InitialTargets")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" DefaultTargets=\"PlantedMarker\">", "attribute DefaultTargets")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" TreatAsLocalProperty=\"PlantedMarker\">", "attribute TreatAsLocalProperty")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" Condition=\"PlantedMarker\">", "attribute Condition")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" Label=\"PlantedMarker\">", "attribute Label")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" ToolsVersion=\"PlantedMarker\">", "unknown attribute")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" PlantedMarkerNameThatNoListHoldsAtAllXyz=\"x\">", "unknown attribute")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" xmlns:PlantedMarker=\"urn:x\">", "unknown attribute")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" xmlns=\"\">", "unknown attribute")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">", "not plain XML")]
    [InlineData("<Project Sdk=\"Microsoft.NET.Sdk\">", "<Project Sdk=\"Microsoft.NET.Sdk\">PlantedMarker", "not plain XML")]
    public void Check_AChangeInTheProjectFile_IsRefused(string old, string replacement, string reason)
    {
        _park.Replace(Csproj, old, replacement);

        _park.AssertRefused(Csproj + ": " + reason);
    }

    // --- the three other MSBuild files ---

    [Theory]
    [InlineData(Props, "<Project Sdk=\"Microsoft.NET.Sdk\" />", "attribute Sdk")]
    [InlineData(Props, "<Project Condition=\"PlantedMarker\" />", "attribute Condition")]
    [InlineData(Props, "<Project><ItemGroup><Compile Include=\"parked/*.cs\" /></ItemGroup></Project>", "element Compile")]
    [InlineData(Props, "<Project><Target Name=\"PlantedMarker\" /></Project>", "element Target")]
    [InlineData(Props, "<Project><Import Project=\"PlantedMarker\" /></Project>", "element Import")]
    [InlineData(Props, "<Project><PropertyGroup><EnableDefaultItems>true</EnableDefaultItems></PropertyGroup></Project>", "value of EnableDefaultItems")]
    [InlineData(Props, "<Project><PropertyGroup><ImportDirectoryBuildTargets>false</ImportDirectoryBuildTargets></PropertyGroup></Project>", "unknown element")]
    [InlineData(Props, "<Project>PlantedMarker</Project>", "not plain XML")]
    [InlineData(Props, "<PlantedMarkerNameThatNoListHoldsAtAllXyz />", "unknown element")]
    [InlineData(Props, "<project />", "unknown element")]
    [InlineData(Targets, "<Project><Target Name=\"PlantedMarker\" AfterTargets=\"Build\"><Exec Command=\"PlantedMarker\" /></Target></Project>", "element Target")]
    [InlineData(Targets, "<Project><PropertyGroup><EnableDefaultCompileItems>true</EnableDefaultCompileItems></PropertyGroup></Project>", "value of EnableDefaultCompileItems")]
    [InlineData(Targets, "<Project><ItemGroup><Compile Include=\"parked/*.cs\" /></ItemGroup></Project>", "element Compile")]
    [InlineData(Targets, "<Project><ItemGroup><None Include=\"PlantedMarker\" /></ItemGroup></Project>", "element None")]
    [InlineData(Targets, "<Project><UsingTask TaskName=\"PlantedMarker\" /></Project>", "element UsingTask")]
    public void Check_AStopFileWithMore_IsRefused(string file, string project, string reason)
    {
        _park.Replace(file, "<Project />", project);

        _park.AssertRefused(file + ": " + reason);
    }

    [Theory]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"*\"", "value of PackageVersion.Version")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"4.*\"", "value of PackageVersion.Version")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"(,)\"", "value of PackageVersion.Version")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"[4.6.1,)\"", "value of PackageVersion.Version")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"(4.6.1,5.0.0)\"", "value of PackageVersion.Version")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"$(PlantedMarker)\"", "value of PackageVersion.Version")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"\"", "value of PackageVersion.Version")]
    [InlineData(" Version=\"[4.6.1]\"", "", "no PackageVersion.Version")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"[4.6.1]\" VersionOverride=\"PlantedMarker\"", "unknown attribute")]
    [InlineData("Version=\"[4.6.1]\"", "Version=\"[4.6.1]\" Condition=\"PlantedMarker\"", "attribute Condition")]
    [InlineData("<ManagePackageVersionsCentrally>true", "<ManagePackageVersionsCentrally>false", "value of ManagePackageVersionsCentrally")]
    [InlineData("<CentralPackageVersionOverrideEnabled>false", "<CentralPackageVersionOverrideEnabled>true", "value of CentralPackageVersionOverrideEnabled")]
    [InlineData("<CentralPackageTransitivePinningEnabled>true", "<CentralPackageTransitivePinningEnabled>false", "value of CentralPackageTransitivePinningEnabled")]
    [InlineData("  </ItemGroup>", "    <Compile Include=\"parked/*.cs\" />\n  </ItemGroup>", "element Compile")]
    [InlineData("  </ItemGroup>", "    <GlobalPackageReference Include=\"PlantedMarker\" Version=\"[1.0.0]\" />\n  </ItemGroup>", "unknown element")]
    public void Check_AChangeInThePackagesProps_IsRefused(string old, string replacement, string reason)
    {
        _park.Replace(Packages, old, replacement);

        _park.AssertRefused(Packages + ": " + reason);
    }

    // --- XML that is not plain ---

    [Theory]
    [InlineData("", "<!DOCTYPE Project>\n")]
    [InlineData("", "<!DOCTYPE Project [<!ENTITY PlantedMarker \"enable\">]>\n")]
    [InlineData("", "<?xml-stylesheet href=\"PlantedMarker\"?>\n")]
    [InlineData("", "\n<?xml version=\"1.0\"?>\n")]
    [InlineData("<Nullable>enable</Nullable>", "<Nullable>&PlantedMarker;</Nullable>")]
    [InlineData("<Nullable>enable</Nullable>", "<Nullable><![CDATA[PlantedMarker]]></Nullable>")]
    [InlineData("<Nullable>enable</Nullable>", "<?PlantedMarker x?><Nullable>enable</Nullable>")]
    [InlineData("<Nullable>enable</Nullable>", "<m:PlantedMarker xmlns:m=\"urn:x\">x</m:PlantedMarker>")]
    [InlineData("<Nullable>enable</Nullable>", "<PlantedMarker:Nullable>enable</PlantedMarker:Nullable>")]
    [InlineData("<Nullable>enable</Nullable>", "<Nullable><a><b><c><d><e>x</e></d></c></b></a></Nullable>")]
    [InlineData("<Nullable>enable</Nullable>", "<Nullable>enable</Nullable>\n<?xml version=\"1.0\"?>")]
    [InlineData("</Project>\n", "</Project>\n<Project />\n")]
    [InlineData("</Project>\n", "</Project>\nPlantedMarker\n")]
    [InlineData("</Project>\n", "")]
    public void Check_AProjectFileThatIsNotPlainXml_IsRefused(string old, string replacement)
    {
        if (old.Length is 0)
        {
            _park.Write(Csproj, replacement + _park.Read(Csproj));
        }
        else
        {
            _park.Replace(Csproj, old, replacement);
        }

        _park.AssertRefused(Csproj + ": not plain XML");
    }

    [Fact]
    public void Check_DepthSixWithAnUnknownElement_IsRefusedByName()
    {
        // The deepest node the reader takes is at depth 6: here the text, below Project, PropertyGroup, Nullable, a,
        // b, c.
        _park.Replace(Csproj, "<Nullable>enable</Nullable>", "<Nullable><a><b><c>x</c></b></a></Nullable>");

        _park.AssertRefused(Csproj + ": unknown element");
    }

    [Fact]
    public void Check_DepthSevenInNuGetConfig_IsNotPlainXml()
    {
        _park.Replace(Config, "<package pattern=\"*\" />", "<package pattern=\"*\"><a><b><c><d /></c></b></a></package>");

        _park.AssertRefused(Config + ": not plain XML");
    }

    [Fact]
    public void Check_CommentsHoldingElements_Pass()
    {
        _park.Replace(Csproj, End, "\n  <!-- <Target Name=\"PlantedMarker\"><Exec Command=\"x\" /></Target> -->" + End);

        Assert.Null(_park.Check());
    }

    [Fact]
    public void Check_AProjectFileWithAUtf8ByteOrderMark_Passes()
    {
        byte[] text = File.ReadAllBytes(_park.PathOf(Csproj));
        File.WriteAllBytes(_park.PathOf(Csproj), [0xEF, 0xBB, 0xBF, .. text]);

        Assert.Null(_park.Check());
    }

    [Fact]
    public void Check_AProjectFileInUtf16_Passes()
    {
        string text = _park.Read(Csproj);
        File.WriteAllBytes(_park.PathOf(Csproj), [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(text)]);

        Assert.Null(_park.Check());
    }

    [Fact]
    public void Check_AProjectFileOfExactlyOneMegabyte_Passes()
    {
        string text = _park.Read(Csproj);
        string padded = text.Replace(End, "\n  <!--" + new string('x', (int)(MB - text.Length - 10)) + "-->" + End, StringComparison.Ordinal);
        _park.Write(Csproj, padded);
        Assert.Equal(MB, new FileInfo(_park.PathOf(Csproj)).Length);

        Assert.Null(_park.Check());
    }

    [Theory]
    [InlineData(Csproj)]
    [InlineData(Props)]
    [InlineData(Targets)]
    [InlineData(Packages)]
    [InlineData(Config)]
    [InlineData(Lock)]
    public void Check_ARootFileOverOneMegabyte_IsRefused(string file)
    {
        _park.WriteSparse(file, MB + 1);

        _park.AssertRefused(file + ": larger than 1 MB");
    }

    [Theory]
    [InlineData(Csproj)]
    [InlineData(Props)]
    [InlineData(Targets)]
    [InlineData(Packages)]
    [InlineData(Config)]
    [InlineData(Lock)]
    public void Check_AnEmptyRootFile_IsRefused(string file)
    {
        _park.Write(file, string.Empty);

        _park.AssertRefused(file + ": empty");
    }

    // --- nuget.config ---

    [Theory]
    [InlineData("<packageSources>\n    <clear />\n", "<packageSources>\n", "clear not first")]
    [InlineData("<packageSourceMapping>\n    <clear />\n", "<packageSourceMapping>\n", "clear not first")]
    [InlineData("    <clear />\n    <add key=\"uicheck\" value=\"packages\" />\n", "    <add key=\"uicheck\" value=\"packages\" />\n    <clear />\n", "clear not first")]
    [InlineData("<packageSources>\n    <clear />", "<packageSources>\n    <clear PlantedMarker=\"x\" />", "unknown attribute")]
    [InlineData("<packageSources>\n    <clear />", "<packageSources>\n    <clear>PlantedMarker</clear>", "not plain XML")]
    [InlineData("  </packageSources>", "    <add key=\"PlantedMarker\" value=\"https://PlantedMarker.example/v3/index.json\" />\n  </packageSources>", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"http://PlantedMarker.example/feed\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"file:///PlantedMarker/feed\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"\\\\PlantedMarker\\share\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"//PlantedMarker/share\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"%PlantedMarker%\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"$(PlantedMarker)\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"~/PlantedMarker\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"packages;PlantedMarker\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"\"", "source not allowed")]
    [InlineData("value=\"packages\"", "value=\"/PlantedMarker/feed\"", "source not relative")]
    [InlineData("value=\"packages\"", "value=\"\\PlantedMarker\\feed\"", "source not relative")]
    [InlineData("value=\"packages\"", "value=\"../PlantedMarker\"", "source outside parkDir")]
    [InlineData("value=\"packages\"", "value=\"packages/../../PlantedMarker\"", "source outside parkDir")]
    [InlineData("value=\"packages\"", "value=\".\"", "source outside parkDir")]
    [InlineData("value=\"packages\"", "value=\"packages/..\"", "source outside parkDir")]
    [InlineData("value=\"packages\"", "value=\"PlantedMarker\"", "source folder missing")]
    [InlineData("value=\"https://api.nuget.org/v3/index.json\"", "value=\"https://PlantedMarker.example/v3/index.json\"", "source not allowed")]
    [InlineData("value=\"https://api.nuget.org/v3/index.json\"", "value=\"http://api.nuget.org/v3/index.json\"", "source not allowed")]
    [InlineData("protocolVersion=\"3\"", "protocolVersion=\"2\"", "value of add.protocolVersion")]
    [InlineData("protocolVersion=\"3\"", "protocolVersion=\"3\" allowInsecureConnections=\"true\"", "unknown attribute")]
    [InlineData("protocolVersion=\"3\"", "protocolVersion=\"3\" disableTLSCertificateVerification=\"true\"", "unknown attribute")]
    [InlineData("<add key=\"uicheck\" value=\"packages\" />", "<add key=\"uicheck\" value=\"packages\" />\n    <add key=\"uicheck\" value=\"packages\" />", "two sources of one key")]
    [InlineData("<add key=\"uicheck\" value=\"packages\" />", "<add key=\"uicheck\" value=\"packages\" />\n    <add key=\"UICHECK\" value=\"packages\" />", "two sources of one key")]
    [InlineData("<add key=\"uicheck\" value=\"packages\" />", "<add key=\"uicheck\" value=\"packages\" />\n    <add key=\"nuget.org\" value=\"packages\" />", "two sources of one key")]
    [InlineData("<add key=\"uicheck\" value=\"packages\" />", "<add key=\"PlantedMarker key\" value=\"packages\" />", "value of add.key")]
    [InlineData("<add key=\"uicheck\" value=\"packages\" />", "<add value=\"packages\" />", "no add.key")]
    [InlineData("<add key=\"uicheck\" value=\"packages\" />", "<remove key=\"PlantedMarker\" />", "unknown element")]
    [InlineData("<packageSource key=\"uicheck\">", "<packageSource key=\"PlantedMarker\">", "mapping of unknown source")]
    [InlineData("<package pattern=\"*\" />", "<package pattern=\"*\" />\n      <package pattern=\"Uicheck.Testing\" />", "Uicheck.Testing not mapped to a folder only")]
    [InlineData("<package pattern=\"*\" />", "<package pattern=\"*\" />\n      <package pattern=\"uicheck.testing\" />", "Uicheck.Testing not mapped to a folder only")]
    [InlineData("      <package pattern=\"Uicheck.Testing\" />\n", "", "Uicheck.Testing not mapped to a folder only")]
    [InlineData("<package pattern=\"Uicheck.Testing\" />", "<package pattern=\"Uicheck.Testing\" />\n      <package pattern=\"PlantedMarker\" />", "folder source maps more than Uicheck.Testing")]
    [InlineData("<package pattern=\"Uicheck.Testing\" />", "<package pattern=\"Uicheck.*\" />", "folder source maps more than Uicheck.Testing")]
    [InlineData("<package pattern=\"Uicheck.Testing\" />", "<package pattern=\"Uicheck.Testing\" />\n      <package pattern=\"*\" />", "folder source maps more than Uicheck.Testing")]
    [InlineData("<package pattern=\"*\" />", "<package pattern=\"PlantedMarker.*\" />", "* not mapped to nuget.org")]
    [InlineData("<package pattern=\"*\" />", "<package pattern=\"PlantedMarker *\" />", "value of package.pattern")]
    [InlineData("<package pattern=\"*\" />", "<package pattern=\"*\" PlantedMarker=\"x\" />", "unknown attribute")]
    [InlineData("<package pattern=\"*\" />", "<package pattern=\"*\">PlantedMarker</package>", "not plain XML")]
    [InlineData("<package pattern=\"*\" />", "<PlantedMarkerNameThatNoListHoldsAtAllXyz pattern=\"*\" />", "unknown element")]
    [InlineData("<configuration>\n", "<configuration>\n  <config><add key=\"globalPackagesFolder\" value=\"PlantedMarker\" /></config>\n", "element config")]
    [InlineData("<configuration>\n", "<configuration>\n  <packageSourceCredentials><uicheck><add key=\"Password\" value=\"PlantedMarker\" /></uicheck></packageSourceCredentials>\n", "element packageSourceCredentials")]
    [InlineData("<configuration>\n", "<configuration>\n  <trustedSigners><author name=\"PlantedMarker\" /></trustedSigners>\n", "element trustedSigners")]
    [InlineData("<configuration>\n", "<configuration>\n  <disabledPackageSources><add key=\"PlantedMarker\" value=\"true\" /></disabledPackageSources>\n", "element disabledPackageSources")]
    [InlineData("<configuration>\n", "<configuration>\n  <fallbackPackageFolders><add key=\"x\" value=\"PlantedMarker\" /></fallbackPackageFolders>\n", "element fallbackPackageFolders")]
    [InlineData("<configuration>\n", "<configuration>\n  <packageRestore><add key=\"enabled\" value=\"PlantedMarker\" /></packageRestore>\n", "element packageRestore")]
    [InlineData("<configuration>\n", "<configuration>\n  <PlantedMarkerNameThatNoListHoldsAtAllXyz />\n", "unknown element")]
    [InlineData("<configuration>\n", "<configuration>\n  <packageSources><clear /></packageSources>\n", "two packageSources")]
    [InlineData("<configuration>\n", "<configuration>\n  <packageSourceMapping><clear /></packageSourceMapping>\n", "two packageSourceMapping")]
    [InlineData("<configuration>\n", "<configuration PlantedMarker=\"x\">\n", "unknown attribute")]
    [InlineData("<configuration>\n", "<configuration>PlantedMarker\n", "not plain XML")]
    [InlineData("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n", "<!DOCTYPE configuration>\n", "not plain XML")]
    public void Check_AChangeInNuGetConfig_IsRefused(string old, string replacement, string reason)
    {
        _park.Replace(Config, old, replacement);

        _park.AssertRefused(Config + ": " + reason);
    }

    // A source that names the folder of the parkDir from the root (on Windows: from the root of the current drive, \x)
    // is not relative, even though it lands inside the parkDir: the copied nuget.config would name the folder of the
    // original parkDir.
    [Fact]
    public void Check_ASourceIntoTheParkDirFromTheRoot_IsRefusedAsNotRelative()
    {
        string inside = Path.Join(_park.ParkDir, "packages");
        string value = OperatingSystem.IsWindows() ? inside[Path.GetPathRoot(inside)!.Length..].Insert(0, "\\") : inside;

        _park.Replace(Config, "value=\"packages\"", "value=\"" + value + "\"");

        _park.AssertRefused(Config + ": source not relative");
    }

    // A source relative to the drive of the parkDir (C:packages) names the folder from the current folder of that drive,
    // not from the parkDir: on Windows it is not relative, even where it would land on the folder of the parkDir; elsewhere
    // the colon is no drive and the source is no folder at all.
    [Fact]
    public void Check_ASourceRelativeToTheDriveOfTheParkDir_IsRefused()
    {
        string drive = OperatingSystem.IsWindows() ? _park.ParkDir[..2] : "C:";

        _park.Replace(Config, "value=\"packages\"", "value=\"" + drive + "packages\"");

        _park.AssertRefused(Config + (OperatingSystem.IsWindows() ? ": source not relative" : ": source not allowed"));
    }

    [Theory]
    [InlineData("packageSources", "no packageSources")]
    [InlineData("packageSourceMapping", "no packageSourceMapping")]
    public void Check_ANuGetConfigWithoutASection_IsRefused(string section, string reason)
    {
        string text = _park.Read(Config);
        int start = text.IndexOf("  <" + section + ">", StringComparison.Ordinal);
        string close = "</" + section + ">\n";
        int end = text.IndexOf(close, start, StringComparison.Ordinal) + close.Length;
        _park.Write(Config, string.Concat(text.AsSpan(0, start), text.AsSpan(end)));

        _park.AssertRefused(Config + ": " + reason);
    }

    [Fact]
    public void Check_AThirdFolderSourceInsideParkDir_IsRefusedWhenItMapsNothing()
    {
        // Decision D of the third fix: every folder source maps Uicheck.Testing, a folder source that maps nothing is
        // refused (it was let through before).
        _park.Write("PlantedMarker/x.txt", "x");
        _park.Replace(Config, "  </packageSources>", "    <add key=\"third\" value=\"PlantedMarker\" />\n  </packageSources>");

        _park.AssertRefused(Config + ": source not mapped");
    }

    [Fact]
    public void Check_AThirdFolderSourceMappedToUicheckTesting_PassesAndIsCopied()
    {
        _park.WriteBytes("feed/Uicheck.Testing.9.9.9.nupkg", [0x50, 0x4B, 3, 4]);
        _park.Replace(Config, "  </packageSources>", "    <add key=\"third\" value=\"feed\" />\n  </packageSources>");
        _park.Replace(Config, "    <packageSource key=\"nuget.org\">", "    <packageSource key=\"third\">\n      <package pattern=\"Uicheck.Testing\" />\n    </packageSource>\n    <packageSource key=\"nuget.org\">");

        Assert.Null(_park.Check());
        string target = Path.Combine(_park.BuildRoot, "copy");
        ParkProjectCopyResult copy = ParkProjectCopy.Copy(_park.ParkDir, target);
        Assert.True(copy.IsCopied, copy.Refusal?.Line);
        Assert.Equal(2, copy.Packages);
        Assert.True(File.Exists(Path.Combine(target, "feed", "Uicheck.Testing.9.9.9.nupkg")));
    }

    [Theory]
    [InlineData("./packages")]
    [InlineData("packages/")]
    [InlineData("packages/./")]
    [InlineData("packages")]
    public void Check_TwoKeysOfOneFolder_PassAndTheFolderIsCopiedOnce(string value)
    {
        // The copy writes each package with a new-file open: a folder taken twice would fail the second write.
        _park.Replace(Config, "  </packageSources>", "    <add key=\"second\" value=\"" + value + "\" />\n  </packageSources>");
        _park.Replace(Config, "    <packageSource key=\"nuget.org\">", "    <packageSource key=\"second\">\n      <package pattern=\"Uicheck.Testing\" />\n    </packageSource>\n    <packageSource key=\"nuget.org\">");

        Assert.Null(_park.Check());
        ParkProjectCopyResult copy = ParkProjectCopy.Copy(_park.ParkDir, Path.Combine(_park.BuildRoot, "copy"));
        Assert.True(copy.IsCopied, copy.Refusal?.Line);
        Assert.Equal(1, copy.Packages);
    }

    [Fact]
    public void Check_FolderSourcesInTwoLetterCases_AreTwoFoldersOnLinux()
    {
        // On a file system that tells case apart, packages/ and Packages/ are two folders: each one must be there, and
        // the copy takes both. (On Windows the two values are one source, compared like IsBelow.)
        Assert.SkipUnless(OperatingSystem.IsLinux(), "a file system that tells case apart");
        _park.Replace(Config, "  </packageSources>", "    <add key=\"upper\" value=\"Packages\" />\n  </packageSources>");
        _park.Replace(Config, "    <packageSource key=\"nuget.org\">", "    <packageSource key=\"upper\">\n      <package pattern=\"Uicheck.Testing\" />\n    </packageSource>\n    <packageSource key=\"nuget.org\">");

        _park.AssertRefused(Config + ": source folder missing");

        _park.WriteBytes("Packages/Uicheck.Testing.9.9.9.nupkg", [0x50, 0x4B, 3, 4]);
        Assert.Null(_park.Check());
        string target = Path.Combine(_park.BuildRoot, "copy");
        ParkProjectCopyResult copy = ParkProjectCopy.Copy(_park.ParkDir, target);
        Assert.True(copy.IsCopied, copy.Refusal?.Line);
        Assert.Equal(2, copy.Packages);
        Assert.True(File.Exists(Path.Combine(target, "packages", "Uicheck.Testing.1.2.3.nupkg")));
        Assert.True(File.Exists(Path.Combine(target, "Packages", "Uicheck.Testing.9.9.9.nupkg")));
    }

    [Fact]
    public void Check_AFolderSourceThatIsALinkInsideParkDir_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        Directory.Move(_park.PathOf("packages"), _park.PathOf("PlantedMarker"));
        _ = Directory.CreateSymbolicLink(_park.PathOf("packages"), _park.PathOf("PlantedMarker"));

        _park.AssertRefused(Config + ": source through a link");
    }

    [Fact]
    public void Check_AFolderSourceThatIsALinkOutsideParkDir_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string outside = Path.Combine(_park.Root, "PlantedMarker");
        Directory.Move(_park.PathOf("packages"), outside);
        _ = Directory.CreateSymbolicLink(_park.PathOf("packages"), outside);

        _park.AssertRefused(Config + ": source through a link");
    }

    [Fact]
    public void Check_AFolderSourceUnderALinkedFolder_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string outside = Path.Combine(_park.Root, "PlantedMarker");
        _ = Directory.CreateDirectory(Path.Combine(outside, "feed"));
        _ = Directory.CreateSymbolicLink(_park.PathOf("via"), outside);
        _park.Replace(Config, "value=\"packages\"", "value=\"via/feed\"");

        _park.AssertRefused(Config + ": source through a link");
    }

    [Fact]
    public void Check_AFolderSourceOutsideThatExists_IsRefused()
    {
        _ = Directory.CreateDirectory(Path.Combine(_park.Root, "PlantedMarker"));
        _park.Replace(Config, "value=\"packages\"", "value=\"../PlantedMarker\"");

        _park.AssertRefused(Config + ": source outside parkDir");
    }

    [Fact]
    public void Check_AFolderSourceThatIsAFile_IsRefusedAsMissing()
    {
        Directory.Delete(_park.PathOf("packages"), recursive: true);
        _park.Write("packages", "x");

        _park.AssertRefused(Config + ": source folder missing");
    }

    // --- names in the root ---

    [Theory]
    [InlineData("PlantedMarker.csproj", "two project files")]
    [InlineData("PlantedMarker.CSPROJ", "two project files")]
    [InlineData("PlantedMarker.fsproj", "two project files")]
    [InlineData("PlantedMarker.vbproj", "two project files")]
    [InlineData("PlantedMarker.proj", "two project files")]
    [InlineData("PlantedMarker.Proj", "two project files")]
    [InlineData("PlantedMarker.sln", "solution file")]
    [InlineData("PlantedMarker.SLN", "solution file")]
    [InlineData("PlantedMarker.slnx", "solution file")]
    [InlineData("PlantedMarker.SlnX", "solution file")]
    [InlineData("PlantedMarker.slnf", "solution file")]
    [InlineData("PlantedMarker.SLNF", "solution file")]
    [InlineData("Directory.Solution.props", "solution file")]
    [InlineData("directory.solution.targets", "solution file")]
    [InlineData("Parked.csproj.user", "user file")]
    [InlineData("PlantedMarker.USER", "user file")]
    [InlineData("Directory.Build.rsp", "response file")]
    [InlineData("PlantedMarker.RSP", "response file")]
    [InlineData("global.json", "global.json")]
    [InlineData("Global.JSON", "global.json")]
    [InlineData("runtimeconfig.template.json", "runtimeconfig.template.json")]
    [InlineData("RuntimeConfig.Template.JSON", "runtimeconfig.template.json")]
    [InlineData("dotnet.config", "dotnet.config")]
    [InlineData("DOTNET.CONFIG", "dotnet.config")]
    [InlineData("testconfig.json", "testconfig.json")]
    [InlineData("TestConfig.Json", "testconfig.json")]
    [InlineData("app.config", "app.config")]
    [InlineData("App.Config", "app.config")]
    [InlineData("PlantedMarker.runsettings", "runsettings file")]
    [InlineData("PlantedMarker.RunSettings", "runsettings file")]
    [InlineData("PlantedMarker.testsettings", "testsettings file")]
    [InlineData("PlantedMarker.TESTSETTINGS", "testsettings file")]
    [InlineData("parked.csproj", "Parked.csproj: second file in other case")]
    [InlineData("PARKED.CSPROJ", "Parked.csproj: second file in other case")]
    [InlineData("directory.build.props", "Directory.Build.props: second file in other case")]
    [InlineData("Directory.Build.Targets", "Directory.Build.targets: second file in other case")]
    [InlineData("Directory.packages.props", "Directory.Packages.props: second file in other case")]
    [InlineData("NuGet.Config", "nuget.config: second file in other case")]
    [InlineData("NuGet.config", "nuget.config: second file in other case")]
    [InlineData("Packages.Lock.Json", "packages.lock.json: second file in other case")]
    public void Check_ANameInTheRoot_IsRefused(string name, string reason)
    {
        // On Windows a name in other case is the same file: the write replaces the first, no second file is made.
        Assert.SkipWhen(
            OperatingSystem.IsWindows() && reason.EndsWith("second file in other case", StringComparison.Ordinal),
            "two files whose names differ in case only (Unix)");
        _park.Write(name, "<Project />");

        _park.AssertRefused(reason);
    }

    [Theory]
    [InlineData("global.json", "global.json")]
    [InlineData("PlantedMarker.sln", "solution file")]
    [InlineData("Other.csproj", "two project files")]
    public void Check_ANameInTheRootThatIsAFolder_IsRefusedToo(string name, string reason)
    {
        _ = Directory.CreateDirectory(_park.PathOf(name));

        _park.AssertRefused(reason);
    }

    [Theory]
    [InlineData(Props)]
    [InlineData(Targets)]
    [InlineData(Packages)]
    [InlineData(Config)]
    [InlineData(Lock)]
    public void Check_AMissingRootFile_IsRefused(string file)
    {
        _park.Delete(file);

        _park.AssertRefused("missing " + file);
    }

    // --- the kind, the owner and the mode of each file ---

    [Theory]
    [InlineData(Csproj, Csproj)]
    [InlineData(Props, Props)]
    [InlineData(Targets, Targets)]
    [InlineData(Packages, Packages)]
    [InlineData(Config, Config)]
    [InlineData(Lock, Lock)]
    [InlineData("parked/One.cs", "parked file")]
    [InlineData("parked/One.step7.verified.png", "baseline")]
    [InlineData("parked/One.tree.verified.yml", "baseline")]
    [InlineData(GoodParkDir.Package, "package")]
    public void Check_AFileThatIsALink_IsRefused(string relative, string label)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_park.Root, "PlantedMarker-real");
        File.Move(_park.PathOf(relative), real);
        _ = File.CreateSymbolicLink(_park.PathOf(relative), real);

        _park.AssertRefused(label + ": not a regular file");
    }

    [Fact]
    public void Check_AParkedTestThatLinksIntoPending_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _park.Write("parked/pending/PlantedMarker.cs", "#error not accepted");
        _ = File.CreateSymbolicLink(_park.PathOf("parked/Linked.cs"), _park.PathOf("parked/pending/PlantedMarker.cs"));

        _park.AssertRefused("parked file: not a regular file");
    }

    [Fact]
    public void Check_AParkedTestThatIsADanglingLink_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        _ = File.CreateSymbolicLink(_park.PathOf("parked/Linked.cs"), _park.PathOf("parked/PlantedMarker-nowhere.cs"));

        _park.AssertRefused("parked file: not a regular file");
    }

    [Theory]
    [InlineData(Csproj, Csproj)]
    [InlineData(Config, Config)]
    [InlineData(Lock, Lock)]
    [InlineData("parked/One.cs", "parked file")]
    [InlineData("parked/One.step7.verified.png", "baseline")]
    [InlineData(GoodParkDir.Package, "package")]
    public void Check_AFileThatIsAFolder_IsRefused(string relative, string label)
    {
        _park.Delete(relative);
        _ = Directory.CreateDirectory(_park.PathOf(relative));

        _park.AssertRefused(label + ": not a regular file");
    }

    [Theory]
    [InlineData(Csproj, Csproj, UnixFileMode.GroupWrite)]
    [InlineData(Props, Props, UnixFileMode.OtherWrite)]
    [InlineData(Targets, Targets, UnixFileMode.GroupWrite)]
    [InlineData(Packages, Packages, UnixFileMode.OtherWrite)]
    [InlineData(Config, Config, UnixFileMode.GroupWrite)]
    [InlineData(Lock, Lock, UnixFileMode.OtherWrite)]
    [InlineData("parked/One.cs", "parked file", UnixFileMode.GroupWrite)]
    [InlineData("parked/One.step7.verified.png", "baseline", UnixFileMode.OtherWrite)]
    [InlineData("parked/One.tree.verified.yml", "baseline", UnixFileMode.GroupWrite)]
    [InlineData(GoodParkDir.Package, "package", UnixFileMode.OtherWrite)]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Check_AFileWritableByOthers_IsRefused(string relative, string label, UnixFileMode extra)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        File.SetUnixFileMode(_park.PathOf(relative), UnixFileMode.UserRead | UnixFileMode.UserWrite | extra);

        _park.AssertRefused(label + ": writable by others");
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Check_FilesReadableByOthers_Pass()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        foreach (string file in (string[])[Csproj, Config, "parked/One.cs", GoodParkDir.Package])
        {
            File.SetUnixFileMode(
                _park.PathOf(file),
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        Assert.Null(_park.Check());
    }

    [Theory]
    [InlineData(Csproj, Csproj)]
    [InlineData(Props, Props)]
    [InlineData(Targets, Targets)]
    [InlineData(Packages, Packages)]
    [InlineData(Config, Config)]
    [InlineData(Lock, Lock)]
    [InlineData("parked/One.cs", "parked file")]
    [InlineData("parked/One.step7.verified.png", "baseline")]
    [InlineData("parked/One.tree.verified.yml", "baseline")]
    [InlineData(GoodParkDir.Package, "package")]
    public void Check_AFileOfAnotherUser_IsRefused(string relative, string label)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");

        _park.AssertRefused(label + ": not owned by the user", new OneForeignFile(_park.PathOf(relative)));
    }

    [Fact]
    public void Check_AnOwnerProofThatFails_IsNotOwned()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");

        _park.AssertRefused(Csproj + ": not owned by the user", new OneForeignFile(_park.PathOf(Csproj), fails: true));
    }

    [Fact]
    public void Check_AnOwnerProofOfTheUser_Passes() =>
        Assert.Null(_park.Check(new OneForeignFile(Path.Combine(_park.Root, "nothing"))));

    // A proof that gives every path to the user but cannot read an open file proves nothing about the file that was
    // opened: the first file read is refused, never judged by its path (which may name another file by then).
    [Fact]
    public void Check_AnOwnerProofOfPathsOnly_RefusesTheFirstOpenFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");

        Answer? answer = _park.Check(new PathsOnly());

        Assert.NotNull(answer);
        Assert.StartsWith("test project refused: ", answer.Line, StringComparison.Ordinal);
        Assert.EndsWith(": not owned by the user", answer.Line, StringComparison.Ordinal);
        Assert.Equal(ExitCode.Usage, answer.Code);
    }

    [Theory]
    [InlineData("parked/One.cs", "parked file")]
    [InlineData("parked/One.step7.verified.png", "baseline")]
    [InlineData("parked/One.tree.verified.yml", "baseline")]
    [InlineData(GoodParkDir.Package, "package")]
    public void Check_AnEmptyOtherFile_IsRefused(string relative, string label)
    {
        _park.Write(relative, string.Empty);

        _park.AssertRefused(label + ": empty");
    }

    // --- parked/ ---

    [Fact]
    public void Check_ParkedIsALink_IsRefused()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_park.Root, "PlantedMarker");
        Directory.Move(_park.PathOf("parked"), real);
        _ = Directory.CreateSymbolicLink(_park.PathOf("parked"), real);

        _park.AssertRefused("parked is a link");
    }

    [Theory]
    [InlineData("parked/PlantedMarker.csproj")]
    [InlineData("parked/PlantedMarker.fsproj")]
    [InlineData("parked/PlantedMarker.proj")]
    [InlineData("parked/PlantedMarker.props")]
    [InlineData("parked/PlantedMarker.targets")]
    [InlineData("parked/Directory.Build.props")]
    [InlineData("parked/Directory.Build.TARGETS")]
    public void Check_AProjectOrImportInParked_IsRefused(string relative)
    {
        _park.Write(relative, "<Project />");

        _park.AssertRefused("parked: project file");
    }

    [Fact]
    public void Check_FiveHundredTests_PassAndOneMoreIsRefused()
    {
        for (int index = 0; index < 498; index++)
        {
            _park.Write("parked/T" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".cs", "x");
        }

        Assert.Null(_park.Check());

        _park.Write("parked/PlantedMarker.cs", "x");
        _park.AssertRefused("parked: more than 500 tests");
    }

    [Fact]
    public void Check_AThousandBaselines_PassAndOneMoreIsRefused()
    {
        for (int index = 0; index < 998; index++)
        {
            string name = "parked/B" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _park.Write(name + (index % 2 is 0 ? ".tree.verified.yml" : ".verified.png"), "x");
        }

        Assert.Null(_park.Check());

        _park.Write("parked/PlantedMarker.verified.png", "x");
        _park.AssertRefused("parked: more than 1000 baselines");
    }

    [Fact]
    public void Check_ATestOfOneMegabyte_PassesAndOneByteMoreIsRefused()
    {
        _park.WriteSparse("parked/PlantedMarker.cs", MB);
        Assert.Null(_park.Check());

        _park.WriteSparse("parked/PlantedMarker.cs", MB + 1);
        _park.AssertRefused("parked file: larger than 1 MB");
    }

    [Fact]
    public void Check_ATreeBaselineOverOneMegabyte_IsRefused()
    {
        _park.WriteSparse("parked/PlantedMarker.tree.verified.yml", MB + 1);

        _park.AssertRefused("baseline: larger than 1 MB");
    }

    [Fact]
    public void Check_AnImageBaselineOf32Megabytes_PassesAndOneByteMoreIsRefused()
    {
        _park.WriteSparse("parked/PlantedMarker.verified.png", 32 * MB);
        Assert.Null(_park.Check());

        _park.WriteSparse("parked/PlantedMarker.verified.png", (32 * MB) + 1);
        _park.AssertRefused("baseline: larger than 32 MB");
    }

    // --- packages of the folder source ---

    [Fact]
    public void Check_APackageOf64Megabytes_PassesAndOneByteMoreIsRefused()
    {
        _park.WriteSparse("packages/PlantedMarker.nupkg", 64 * MB);
        Assert.Null(_park.Check());

        _park.WriteSparse("packages/PlantedMarker.nupkg", (64 * MB) + 1);
        _park.AssertRefused("package: larger than 64 MB");
    }

    [Fact]
    public void Check_PackagesOverTwoHundredMegabytes_AreRefused()
    {
        _park.WriteSparse("packages/A.nupkg", 64 * MB);
        _park.WriteSparse("packages/B.nupkg", 64 * MB);
        _park.WriteSparse("packages/C.nupkg", 64 * MB);
        _park.WriteSparse("packages/D.nupkg", (8 * MB) - 7);
        Assert.Null(_park.Check());

        _park.WriteSparse("packages/D.nupkg", (8 * MB) - 6);
        _park.AssertRefused("packages: larger than 200 MB in total");
    }

    [Fact]
    public void Check_AHundredPackages_PassAndOneMoreIsRefused()
    {
        for (int index = 0; index < 99; index++)
        {
            _park.Write("packages/P" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".nupkg", "x");
        }

        Assert.Null(_park.Check());

        _park.Write("packages/PlantedMarker.nupkg", "x");
        _park.AssertRefused("packages: more than 100");
    }

    // --- the sum of the tests and baselines ---

    [Fact]
    public void Check_TestsAndBaselinesOfTwoHundredMegabytes_PassAndOneByteMoreIsRefused()
    {
        long small = ParkedBytes();
        for (int index = 0; index < 6; index++)
        {
            _park.WriteSparse("parked/A" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".verified.png", 32 * MB);
        }

        _park.WriteSparse("parked/Big.cs", MB);
        _park.WriteSparse("parked/Big.tree.verified.yml", MB);
        _park.WriteSparse("parked/A6.verified.png", (6 * MB) - small);
        Assert.Equal(200 * MB, ParkedBytes());
        Assert.Null(_park.Check());

        // One more byte, in a test: the tests count to the sum as the baselines do.
        _park.Write("parked/PlantedMarker.cs", "x");
        _park.AssertRefused("parked: larger than 200 MB in total");
    }

    // --- the look at the open file: what the path showed may have been swapped before the open ---

    [Theory]
    [InlineData(Csproj)]
    [InlineData(Config)]
    [InlineData(Lock)]
    public void Check_ARootFileThatGrowsBetweenTheLookAndTheOpen_IsRefusedOnTheOpenFile(string file)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix proof of the owner (Windows reads the owner through WindowsDacl)");
        OwnerHook hook = new(_park.PathOf(file), 1, () => _park.WriteSparse(file, MB + 1));

        _park.AssertRefused(file + ": larger than 1 MB", hook);
        Assert.True(hook.Ran);
    }

    [Fact]
    public void Check_ARootFileEmptiedBetweenTheLookAndTheOpen_IsRefusedOnTheOpenFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the Unix proof of the owner (Windows reads the owner through WindowsDacl)");
        OwnerHook hook = new(_park.PathOf(Csproj), 1, () => _park.Write(Csproj, string.Empty));

        _park.AssertRefused(Csproj + ": empty", hook);
        Assert.True(hook.Ran);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Check_ARootFileSwappedForALinkBetweenTheLookAndTheOpen_IsRefusedOnTheOpenFile()
    {
        // The open follows the link (.NET has no O_NOFOLLOW): the path is looked at again after the open.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix symbolic links");
        string real = Path.Combine(_park.Root, "PlantedMarker-real.csproj");
        File.Copy(_park.PathOf(Csproj), real);
        File.SetUnixFileMode(real, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        OwnerHook hook = new(_park.PathOf(Csproj), 1, () =>
        {
            _park.Delete(Csproj);
            _ = File.CreateSymbolicLink(_park.PathOf(Csproj), real);
        });

        _park.AssertRefused(Csproj + ": not a regular file", hook);
        Assert.True(hook.Ran);
    }

    [Theory]
    [InlineData(Csproj, UnixFileMode.GroupWrite)]
    [InlineData(Packages, UnixFileMode.OtherWrite)]
    [InlineData(Lock, UnixFileMode.GroupWrite)]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Check_ARootFileMadeWritableByOthersAfterTheOpen_IsRefusedOnTheOpenFile(string file, UnixFileMode extra)
    {
        // The mode bits are the part of "the file of the user alone" a test can change without root; a file of another
        // owner cannot be made without root, so the owner on the open file is reached only through the proof (below).
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permissions");
        string path = _park.PathOf(file);
        OwnerHook hook = new(path, 2, () => File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | extra));

        _park.AssertRefused(file + ": writable by others", hook);
        Assert.True(hook.Ran);
    }

    [Fact]
    public void Check_AProofThatGivesTheOpenFileToAnotherUser_IsNotOwned()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix owners");
        OwnerHook hook = new(_park.PathOf(Config), 2, () => { }, ownerThen: 2000);

        _park.AssertRefused(Config + ": not owned by the user", hook);
        Assert.True(hook.Ran);
    }

    // The sum of the sizes of the files at the top of parked/ (here all of them tests or baselines).
    private long ParkedBytes() =>
        Directory.EnumerateFiles(_park.PathOf("parked")).Sum(path => new FileInfo(path).Length);

    // A proof of the owner that gives the one path to another user, or fails on it.
    private sealed class OneForeignFile(string foreign, bool fails = false) : IStateDirectoryOwner
    {
        public uint CurrentUser => 1000;

        public uint? OwnerOf(string path)
        {
            if (!string.Equals(path, foreign, StringComparison.Ordinal))
            {
                return 1000;
            }

            return fails ? throw new IOException("no proof") : 2000u;
        }

        // The open file has the owner of its path.
        public uint? OwnerOf(FileStream file, string path) => OwnerOf(path);
    }

    // A proof that reads paths only: the default of the interface proves nothing on an open file.
    private sealed class PathsOnly : IStateDirectoryOwner
    {
        public uint CurrentUser => 1000;

        public uint? OwnerOf(string path) => 1000;
    }
}
