using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Uicheck.Host.Tests;

// scripts/verify-release.sh on hand-made releases: a good zip, package and hash file pass;
// each refusal is seen once, with its exact line. The zip holds the real uicheck.dll of this build (the script runs
// it) and the parked-template/ that scripts/parked-template.sh writes; the package holds the Uicheck.Core.dll and
// Uicheck.Acuui.dll of the zip. The scripts run as child processes: large (R-025).
public sealed class VerifyReleaseTests : IDisposable
{
    private const uint CentralHeaderSignature = 0x02014b50;
    private const uint EndRecordSignature = 0x06054b50;

    // The parked-template/ entries the script expects, as its line prints them (sorted, a space after each).
    private const string ExpectedTemplate =
        "parked-template/Directory.Build.props parked-template/Directory.Build.targets parked-template/Directory.Packages.props"
        + " parked-template/Parked.csproj parked-template/nuget.config ";

    // The line of an entry of the package with a name Windows changes, up to the names.
    private const string WindowsName =
        "FAIL archive: entries of {nupkg} hold a name Windows changes (< > : | \" * ? or a segment ending in . or a space): ";

    // The folder of the core-properties part of the package, and the name the good release gives the part (the random
    // hex id of the SDKs before 11).
    private const string CorePropertiesFolder = "package/services/metadata/core-properties/";
    private const string HexCoreProperties = "0a1b2c3d.psmdcp";

    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(2);

    private readonly string _scratch = Directory.CreateTempSubdirectory("uicheck-verify-").FullName;
    private readonly string _release;
    private readonly string _repository = ParkedTemplate.FindRepositoryRoot();
    private readonly string _uicheck = UicheckOutputDir();
    private readonly string _packageVersion;

    public VerifyReleaseTests()
    {
        _release = Directory.CreateDirectory(Path.Combine(_scratch, "release")).FullName;

        // The script compares --version (the informational version) with the x.y.z of the name of the hash file.
        string informational = FileVersionInfo.GetVersionInfo(Path.Combine(_uicheck, "uicheck.dll")).ProductVersion
            ?? throw new InvalidOperationException("uicheck.dll has no product version");
        _packageVersion = informational.Split('+', '-')[0] + "-dirty";
    }

    private string ZipName => "uicheck-" + _packageVersion + "-win-x64.zip";

    private string NupkgName => "Uicheck.Testing." + _packageVersion + ".nupkg";

    private string HashName => "uicheck-" + _packageVersion + ".sha256";

    private string HashPath => Path.Combine(_release, HashName);

    public void Dispose()
    {
        if (!Directory.Exists(_scratch))
        {
            return;
        }

        Directory.Delete(_scratch, recursive: true);
    }

    [Fact]
    public async Task Verify_AGoodRelease_PassesAsync()
    {
        Write(await GoodAsync(), _release);

        (int code, string output) = await VerifyAsync(Path.Combine(_repository, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 0, output);
        Assert.Contains("verify-release: OK " + ZipName, output, StringComparison.Ordinal);
        Assert.DoesNotContain("FAIL", output, StringComparison.Ordinal);
        Assert.DoesNotContain("run: skipped", output, StringComparison.Ordinal);
    }

    // {v}: the package version, {zip} and {nupkg}: the names of the archives.
    [Theory]
    [InlineData("hash-one-line", "FAIL hash: {hash} is not exactly the two lines ", 1)]
    [InlineData("hash-three-lines", "FAIL hash: {hash} is not exactly the two lines ", 1)]
    [InlineData("hash-wrong", "FAIL hash: {zip} or {nupkg} does not match {hash}", 1)]
    [InlineData("hash-name-with-path", "FAIL hash: {hash} is not exactly the two lines ", 1)]
    [InlineData("nupkg-dotdot", "FAIL archive: entries of {nupkg} leave the folder: ../evil.dll", 1)]
    [InlineData("nupkg-absolute", "FAIL archive: entries of {nupkg} leave the folder: /abs/evil.dll", 1)]
    [InlineData("nupkg-backslash", "FAIL archive: entries of {nupkg} hold a backslash: lib\\net10.0\\evil.dll", 1)]
    // Names Windows maps onto another file: a colon (an alternate stream), a <, a segment ending in a dot, one ending in
    // a space.
    [InlineData("nupkg-colon", WindowsName + "lib/net10.0/Uicheck.Core.dll:evil", 1)]
    [InlineData("zip-colon", "FAIL archive: entries of {zip} hold a name Windows changes (< > : | \" * ? or a segment ending in . or a space): uicheck.exe::$DATA", 1)]
    [InlineData("nupkg-less-than", WindowsName + "lib/net10.0/evil<1.dll", 1)]
    [InlineData("nupkg-segment-dot", WindowsName + "lib./net10.0/evil.dll", 1)]
    [InlineData("nupkg-segment-space", WindowsName + "lib/net10.0 /evil.dll", 1)]
    [InlineData("nupkg-last-dot", WindowsName + "lib/net10.0/evil.dll.", 1)]
    [InlineData("nupkg-case-duplicate", "FAIL archive: duplicate entry names in {nupkg}: lib/net10.0/uicheck.core.dll", 1)]
    [InlineData("nupkg-over-1gib", "FAIL archive: {nupkg} unpacks to more than 1073741824 bytes, or its size cannot be read", 1)]
    [InlineData("nupkg-symlink", "FAIL archive: symlink entries in {nupkg}: l", 1)]
    // link.dll is also a top-level file off the allow-list.
    [InlineData("zip-unpacked-symlink", "FAIL archive: symlinks unpacked from {zip}: link.dll", 2)]
    [InlineData("nupkg-no-core", "FAIL package: entry missing: lib/net10.0/Uicheck.Core.dll", 1)]
    [InlineData("nupkg-other-core", "FAIL package: lib/net10.0/Uicheck.Core.dll is not the Uicheck.Core.dll of the zip (SHA-256)", 1)]
    [InlineData("nupkg-other-acuui", "FAIL package: lib/net10.0/Uicheck.Acuui.dll is not the Uicheck.Acuui.dll of the zip (SHA-256)", 1)]
    [InlineData("nuspec-comment", "FAIL package: the nuspec holds a comment, a DTD, a CDATA section or an entity (<!--, <!DOCTYPE, <![CDATA[ or &)", 1)]
    [InlineData("nuspec-dtd", "FAIL package: the nuspec holds a comment, a DTD, a CDATA section or an entity (<!--, <!DOCTYPE, <![CDATA[ or &)", 1)]
    [InlineData("nuspec-cdata", "FAIL package: the nuspec holds a comment, a DTD, a CDATA section or an entity (<!--, <!DOCTYPE, <![CDATA[ or &)", 1)]
    [InlineData("nuspec-entity", "FAIL package: the nuspec holds a comment, a DTD, a CDATA section or an entity (<!--, <!DOCTYPE, <![CDATA[ or &)", 1)]
    [InlineData("nuspec-tab-dependency", "FAIL package: forbidden dependencies: Verify.NUnit [28.0.0]", 2)]
    [InlineData("nuspec-second-group", "FAIL package: the dependencies are not one group for net10.0: <group targetFramework=\"net10.0\"> <group targetFramework=\"netstandard2.0\" />", 1)]
    [InlineData("nuspec-extra-dependency", "FAIL package: the dependencies are '", 1)]
    [InlineData("nuspec-verify-dependency", "FAIL package: forbidden dependencies: Verify.NUnit [28.0.0]", 2)]
    [InlineData("nuspec-other-version", "FAIL package: the nuspec version is not {v}", 1)]
    [InlineData("zip-pdb", "FAIL zip: forbidden entries: uicheck.pdb", 1)]
    [InlineData("zip-nunit", "FAIL zip: forbidden entries: nunit.framework.dll", 1)]
    [InlineData("zip-testing", "FAIL zip: forbidden entries: Uicheck.Testing.dll", 1)]

    // The allow-list: a top-level file that is no required entry, a node of the driver other than win32_x64, a case
    // variant of a required name (which also leaves the required name missing) and of an allowed folder.
    [InlineData("zip-extra-top", "FAIL zip: forbidden entries: extra.txt \n", 1)]
    [InlineData("zip-extra-top-dll", "FAIL zip: forbidden entries: Newtonsoft.Json.dll \n", 1)]
    [InlineData("zip-linux-node", "FAIL zip: forbidden entries: .playwright/node/linux_x64/node \n", 1)]
    [InlineData("zip-case-variant", "FAIL zip: forbidden entries: Playwright.ps1 \n", 2)]
    [InlineData("zip-case-variant-folder", "FAIL zip: forbidden entries: .playwright/node/Win32_x64/node.dll \n", 1)]
    [InlineData("zip-two-outside", "FAIL zip: forbidden entries: .playwright/node/darwin_arm64/node extra.txt \n", 1)]
    [InlineData("template-byte-Parked.csproj", "FAIL template: parked-template/Parked.csproj is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-byte-Directory.Build.props", "FAIL template: parked-template/Directory.Build.props is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-byte-Directory.Build.targets", "FAIL template: parked-template/Directory.Build.targets is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-byte-Directory.Packages.props", "FAIL template: parked-template/Directory.Packages.props is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-byte-nuget.config", "FAIL template: parked-template/nuget.config is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-globstar", "FAIL template: parked-template/Parked.csproj is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-import", "FAIL template: parked-template/Parked.csproj is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-third-source", "FAIL template: parked-template/nuget.config is not the file scripts/parked-template.sh writes for {v}", 1)]
    [InlineData("template-no-targets", "FAIL zip: entry missing: parked-template/Directory.Build.targets", 2)]
    [InlineData("template-extra", "FAIL template: parked-template/ is not exactly " + ExpectedTemplate, 1)]
    [InlineData("template-extra-other-case", "FAIL template: parked-template/ is not exactly " + ExpectedTemplate, 1)]
    public async Task Verify_EachRefusal_FailsWithItsLineAsync(string refusal, string expected, int failures)
    {
        Release release = await GoodAsync();
        Break(release, refusal);
        Write(release, _release);
        BreakHashFile(refusal);

        (int code, string output) = await VerifyAsync(Path.Combine(_repository, "scripts", "verify-release.sh"), HashPath);

        string line = "verify-release: " + expected
            .Replace("{v}", _packageVersion, StringComparison.Ordinal)
            .Replace("{zip}", ZipName, StringComparison.Ordinal)
            .Replace("{nupkg}", NupkgName, StringComparison.Ordinal)
            .Replace("{hash}", HashName, StringComparison.Ordinal);
        Assert.True(code is 1, output);
        Assert.True(output.Split(line).Length is 2, "once: " + line + "\n" + output);
        Assert.EndsWith("verify-release: " + failures.ToString(CultureInfo.InvariantCulture) + " check(s) failed\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("verify-release: OK", output, StringComparison.Ordinal);
    }

    // dotnet pack of SDK 11 names the core-properties part nuget.psmdcp (older SDKs a random hex id, the default of the
    // good release): the allow-list passes it.
    [Fact]
    public async Task Verify_ACorePropertiesPartNamedNuget_PassesAsync()
    {
        Release release = await GoodAsync();
        RenameCoreProperties(release, "nuget.psmdcp");
        Write(release, _release);

        (int code, string output) = await VerifyAsync(Path.Combine(_repository, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 0, output);
        Assert.Contains("verify-release: OK " + ZipName, output, StringComparison.Ordinal);
        Assert.DoesNotContain("FAIL", output, StringComparison.Ordinal);
    }

    // Any other name of the core-properties part is off the allow-list: nuget is matched exactly (case, no suffix, no
    // second dot), next to the hex id.
    [Theory]
    [InlineData("evil.psmdcp")]
    [InlineData("NUGET.psmdcp")]
    [InlineData("nuget2.psmdcp")]
    [InlineData("nuget.x.psmdcp")]
    public async Task Verify_ACorePropertiesPartOfAnotherName_IsAnUnexpectedEntryAsync(string name)
    {
        Release release = await GoodAsync();
        RenameCoreProperties(release, name);
        Write(release, _release);

        (int code, string output) = await VerifyAsync(Path.Combine(_repository, "scripts", "verify-release.sh"), HashPath);

        string line = "verify-release: FAIL package: unexpected entries: " + CorePropertiesFolder + name + " \n";
        Assert.True(code is 1, output);
        Assert.True(output.Split(line).Length is 2, "once: " + line + "\n" + output);
        Assert.EndsWith("verify-release: 1 check(s) failed\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("verify-release: OK", output, StringComparison.Ordinal);
    }

    // The good release has exactly the top-level entries of the real publish of release.sh (its listing: the
    // required files, .playwright/, parked-template/), so the allow-list passes it.
    [Fact]
    public async Task Verify_TheGoodRelease_HasTheTopLevelEntriesOfTheRealPublishAsync()
    {
        Release release = await GoodAsync();

        string[] top = [.. release.Zip.Keys.Select(name => name.Split('/')[0]).Distinct(StringComparer.Ordinal)];

        Assert.Equal(
            [".playwright", "Microsoft.Bcl.AsyncInterfaces.dll", "Microsoft.Playwright.dll", "System.CommandLine.dll",
                "Uicheck.Acuui.dll", "Uicheck.Core.dll", "parked-template", "playwright.ps1", "uicheck.deps.json",
                "uicheck.dll", "uicheck.exe", "uicheck.runtimeconfig.json",],
            top);
    }

    // The zip changed after its hash file was written (one byte appended, the hash file left as it was): refused at
    // the hash, nothing of it is listed or run.
    [Fact]
    public async Task Verify_AZipChangedAfterTheHashFile_IsRefusedAtTheHashAsync()
    {
        Write(await GoodAsync(), _release);
        await using (FileStream zip = new(Path.Combine(_release, ZipName), FileMode.Append))
        {
            zip.WriteByte(0);
        }

        (int code, string output) = await VerifyAsync(Path.Combine(_repository, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 1, output);
        Assert.Equal(
            "verify-release: FAIL hash: " + ZipName + " or " + NupkgName + " does not match " + HashName + "\n"
                + "verify-release: 1 check(s) failed\n",
            output);
    }

    // The script reads only its copies. Observable through a cp on the PATH that does the real copy and then swaps the
    // file of the release it copied from for junk: the hash of the copy matches, so if any later step read the file
    // of the release (list, unpack, run, compare the DLLs), the junk would fail it. The run passes, and the files of
    // the release are junk after it (the swap did happen).
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Verify_ReadsOnlyItsCopies_ASwapAfterTheCopyReachesNoCheckAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a shell script on the PATH");
        Write(await GoodAsync(), _release);
        string bin = Directory.CreateDirectory(Path.Combine(_scratch, "bin")).FullName;
        string fakeCp = Path.Combine(bin, "cp");
        await File.WriteAllTextAsync(
            fakeCp,
            "#!/bin/sh\n"
            + "PATH=\"$UICHECK_TEST_REAL_PATH\" cp \"$@\" || exit $?\n"
            + "for argument in \"$@\"; do\n"
            + "  if [ \"$(dirname -- \"$argument\")\" = \"$UICHECK_TEST_RELEASE\" ]; then\n"
            + "    printf 'swapped' > \"$argument\"\n"
            + "  fi\n"
            + "done\n",
            TestContext.Current.CancellationToken);
        File.SetUnixFileMode(fakeCp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        (int code, string output) = await VerifyAsync(
            Path.Combine(_repository, "scripts", "verify-release.sh"),
            HashPath,
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["PATH"] = bin + ":" + path,
                ["UICHECK_TEST_REAL_PATH"] = path,
                ["UICHECK_TEST_RELEASE"] = _release,
            });

        Assert.True(code is 0, output);
        Assert.Contains("verify-release: OK " + ZipName, output, StringComparison.Ordinal);
        Assert.Equal("swapped", await File.ReadAllTextAsync(Path.Combine(_release, ZipName), TestContext.Current.CancellationToken));
        Assert.Equal("swapped", await File.ReadAllTextAsync(Path.Combine(_release, NupkgName), TestContext.Current.CancellationToken));
    }

    // A failed check of the zip: the managed entry of the release is not run, and the line says so.
    [Fact]
    public async Task Verify_AFailedCheckBeforeTheRun_SkipsTheRunAsync()
    {
        Release release = await GoodAsync();
        Break(release, "zip-pdb");
        Write(release, _release);

        (int code, string output) = await VerifyAsync(Path.Combine(_repository, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 1, output);
        Assert.Contains("verify-release: run: skipped (failed checks before it: 1)\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("FAIL run:", output, StringComparison.Ordinal);
    }

    // A checkout whose scripts/parked-template.sh fails (here: Directory.Packages.props without the pin of
    // NUnit3TestAdapter, a package the nuspec does not name): the template check fails with its line. The checkout
    // is a copy of the scripts, the template project and the pins in the scratch folder.
    [Fact]
    public async Task Verify_WhenTheGeneratorFails_FailsTheTemplateCheckAsync()
    {
        Release release = await GoodAsync();
        Write(release, _release);
        string checkout = Path.Combine(_scratch, "checkout");
        foreach (string file in (string[])["scripts/verify-release.sh", "scripts/parked-template.sh", "tests/Uicheck.Parked.Template/Uicheck.Parked.Template.csproj"])
        {
            string target = Path.Combine(checkout, file);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(_repository, file), target);
        }

        string[] pins = await File.ReadAllLinesAsync(
            Path.Combine(_repository, "Directory.Packages.props"), TestContext.Current.CancellationToken);
        await File.WriteAllLinesAsync(
            Path.Combine(checkout, "Directory.Packages.props"),
            pins.Where(line => !line.Contains("Include=\"NUnit3TestAdapter\"", StringComparison.Ordinal)),
            TestContext.Current.CancellationToken);

        (int code, string output) = await VerifyAsync(Path.Combine(checkout, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 1, output);
        Assert.Contains("verify-release: FAIL template: scripts/parked-template.sh " + _packageVersion + " failed\n", output, StringComparison.Ordinal);
        Assert.Contains("verify-release: run: skipped (failed checks before it: 1)\n", output, StringComparison.Ordinal);
        Assert.EndsWith("verify-release: 1 check(s) failed\n", output, StringComparison.Ordinal);
    }

    // unzip reads [ ] * ? \ in the path of the archive as a pattern: a release folder with one is refused before
    // anything is read.
    [Fact]
    public async Task Verify_AReleaseFolderWithABracket_IsRefusedAsync()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_scratch, "release[1]")).FullName;
        Write(await GoodAsync(), folder);

        (int code, string output) = await VerifyAsync(
            Path.Combine(_repository, "scripts", "verify-release.sh"), Path.Combine(folder, HashName));

        Assert.True(code is 1, output);
        Assert.Equal(
            "verify-release: the release folder path holds [ ] * ? or \\ (unzip reads them as a pattern): " + folder + "\n",
            output);
    }

    // The scratch folder is under artifacts/ of the checkout that runs the script, owner-only, never beside the
    // release, and gone after the run. Seen through a cp on the PATH that does the real copy and logs the mode and the
    // path of the folder it copied into. The checkout is a copy of what the script reads.
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Verify_TheScratchFolder_IsUnderArtifactsOfTheCheckoutAndGoneAfterwardsAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a shell script on the PATH");
        Write(await GoodAsync(), _release);
        string checkout = CopyCheckout("checkout");
        string bin = Directory.CreateDirectory(Path.Combine(_scratch, "bin")).FullName;
        string log = Path.Combine(_scratch, "cp.log");
        string fakeCp = Path.Combine(bin, "cp");
        await File.WriteAllTextAsync(
            fakeCp,
            "#!/bin/sh\n"
            + "PATH=\"$UICHECK_TEST_REAL_PATH\" cp \"$@\" || exit $?\n"
            + "for last in \"$@\"; do :; done\n"
            + "PATH=\"$UICHECK_TEST_REAL_PATH\" stat -c '%a %n' -- \"$(dirname -- \"$last\")\" >> \"$UICHECK_TEST_LOG\"\n",
            TestContext.Current.CancellationToken);
        File.SetUnixFileMode(fakeCp, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        (int code, string output) = await VerifyAsync(
            Path.Combine(checkout, "scripts", "verify-release.sh"),
            HashPath,
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["PATH"] = bin + ":" + path,
                ["UICHECK_TEST_REAL_PATH"] = path,
                ["UICHECK_TEST_LOG"] = log,
            });

        Assert.True(code is 0, output);
        Assert.Contains("verify-release: OK " + ZipName, output, StringComparison.Ordinal);
        string[] copies = await File.ReadAllLinesAsync(log, TestContext.Current.CancellationToken);
        Assert.Equal(2, copies.Length);
        Assert.Equal(copies[0], copies[1]);
        Assert.StartsWith("700 " + Path.Combine(checkout, "artifacts", "verify."), copies[0], StringComparison.Ordinal);
        Assert.False(Directory.Exists(copies[0]["700 ".Length..]));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(checkout, "artifacts")));
        string[] expected = [.. new[] { HashName, NupkgName, ZipName }.Order(StringComparer.Ordinal)];
        string[] left = [.. Directory.EnumerateFileSystemEntries(_release).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal)];
        Assert.Equal(expected, left);
    }

    // A refusal that stops the script after the scratch folder was made (the zip does not match the hash file) leaves
    // no scratch folder either.
    [Fact]
    public async Task Verify_AStopAfterTheScratchFolder_LeavesNoScratchFolderAsync()
    {
        Write(await GoodAsync(), _release);
        BreakHashFile("hash-wrong");
        string checkout = CopyCheckout("checkout");

        (int code, string output) = await VerifyAsync(Path.Combine(checkout, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 1, output);
        Assert.Contains("verify-release: FAIL hash: " + ZipName + " or " + NupkgName + " does not match " + HashName + "\n", output, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(checkout, "artifacts")));
    }

    // unzip reads the copies from under the checkout: a checkout path with [ ] * ? \ is refused before anything of
    // the release is copied.
    [Fact]
    public async Task Verify_ACheckoutWithABracket_IsRefusedAsync()
    {
        Write(await GoodAsync(), _release);
        string checkout = CopyCheckout("check[1]");

        (int code, string output) = await VerifyAsync(Path.Combine(checkout, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 1, output);
        Assert.Equal(
            "verify-release: the checkout path holds [ ] * ? or \\ (unzip reads them as a pattern): " + checkout + "\n",
            output);
        Assert.False(Directory.Exists(Path.Combine(checkout, "artifacts")));
    }

    // A linked artifacts/ of the checkout is refused: no scratch folder is made where the link points.
    [Fact]
    public async Task Verify_ALinkedArtifactsFolder_IsRefusedAsync()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux");
        Write(await GoodAsync(), _release);
        string checkout = CopyCheckout("checkout");
        string outside = Directory.CreateDirectory(Path.Combine(_scratch, "outside")).FullName;
        _ = Directory.CreateSymbolicLink(Path.Combine(checkout, "artifacts"), outside);

        (int code, string output) = await VerifyAsync(Path.Combine(checkout, "scripts", "verify-release.sh"), HashPath);

        Assert.True(code is 1, output);
        Assert.Equal("verify-release: " + Path.Combine(checkout, "artifacts") + " is a symlink\n", output);
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }

    // A checkout in the scratch folder with what the script reads: the scripts, the template project and the pins.
    private string CopyCheckout(string name)
    {
        string checkout = Path.Combine(_scratch, name);
        foreach (string file in (string[])["scripts/verify-release.sh", "scripts/parked-template.sh", "tests/Uicheck.Parked.Template/Uicheck.Parked.Template.csproj", "Directory.Packages.props"])
        {
            string target = Path.Combine(checkout, file);
            _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(_repository, file), target);
        }

        return checkout;
    }

    // Where the referenced project built uicheck.dll (the metadata of the project file).
    private static string UicheckOutputDir()
    {
        foreach (AssemblyMetadataAttribute metadata in typeof(VerifyReleaseTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("UicheckOutputDir metadata is missing");
    }

    // Each case of the archives changes one thing of the good release.
    private void Break(Release release, string refusal)
    {
        Action<Release>? change = refusal switch
        {
            "nupkg-dotdot" => r => r.Nupkg["../evil.dll"] = Bytes("x"),
            "nupkg-absolute" => r => r.Nupkg["/abs/evil.dll"] = Bytes("x"),
            "nupkg-backslash" => r => r.Nupkg["lib\\net10.0\\evil.dll"] = Bytes("x"),
            "nupkg-colon" => r => r.Nupkg["lib/net10.0/Uicheck.Core.dll:evil"] = Bytes("x"),
            "zip-colon" => r => r.Zip["uicheck.exe::$DATA"] = Bytes("MZ"),
            "nupkg-less-than" => r => r.Nupkg["lib/net10.0/evil<1.dll"] = Bytes("x"),
            "nupkg-segment-dot" => r => r.Nupkg["lib./net10.0/evil.dll"] = Bytes("x"),
            "nupkg-segment-space" => r => r.Nupkg["lib/net10.0 /evil.dll"] = Bytes("x"),
            "nupkg-last-dot" => r => r.Nupkg["lib/net10.0/evil.dll."] = Bytes("x"),
            "nupkg-case-duplicate" => r => r.Nupkg["lib/net10.0/uicheck.core.dll"] = r.Nupkg["lib/net10.0/Uicheck.Core.dll"],

            // The listed size of one entry, in the central directory, over the ceiling: zipinfo sums the listed
            // sizes, and nothing is unpacked.
            "nupkg-over-1gib" => r => r.NupkgPatch = zip =>
                BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(CentralHeader(zip, "_rels/.rels") + 24), 0x7FFF_FFFF),
            "nupkg-symlink" => r => r.NupkgLinks.Add("lib/net10.0/link.dll"),

            "zip-unpacked-symlink" => r => VmsSymlink(r),
            "nupkg-no-core" => r => _ = r.Nupkg.Remove("lib/net10.0/Uicheck.Core.dll"),
            "nupkg-other-core" => r => r.Nupkg["lib/net10.0/Uicheck.Core.dll"] = OneByteOff(r.Nupkg["lib/net10.0/Uicheck.Core.dll"]),
            "nupkg-other-acuui" => r => r.Nupkg["lib/net10.0/Uicheck.Acuui.dll"] = OneByteOff(r.Nupkg["lib/net10.0/Uicheck.Acuui.dll"]),
            _ => NuspecChange(refusal) ?? ZipChange(refusal),
        };

        // The cases of the hash file change the hash file only.
        change?.Invoke(release);
    }

    private Action<Release>? NuspecChange(string refusal)
    {
        string good = Nuspec(_packageVersion);
        string? nuspec = refusal switch
        {
            "nuspec-comment" => good.Replace("    <authors>", "    <!-- note -->\n    <authors>", StringComparison.Ordinal),
            "nuspec-dtd" => good.Replace("<package ", "<!DOCTYPE package>\n<package ", StringComparison.Ordinal),
            "nuspec-cdata" => good.Replace("    <authors>", "    <description><![CDATA[x]]></description>\n    <authors>", StringComparison.Ordinal),
            "nuspec-entity" => good.Replace("    <authors>", "    <description>a &amp; b</description>\n    <authors>", StringComparison.Ordinal),
            "nuspec-tab-dependency" => good.Replace(
                "      </group>",
                "        <dependency\tid=\"Verify.NUnit\" version=\"[28.0.0]\" />\n      </group>",
                StringComparison.Ordinal),
            "nuspec-second-group" => good.Replace(
                "    </dependencies>",
                "      <group targetFramework=\"netstandard2.0\" />\n    </dependencies>",
                StringComparison.Ordinal),
            "nuspec-extra-dependency" => Nuspec(_packageVersion, ("Newtonsoft.Json", "[13.0.3]")),
            "nuspec-verify-dependency" => Nuspec(_packageVersion, ("Verify.NUnit", "[28.0.0]")),
            "nuspec-other-version" => Nuspec("9.9.9"),
            _ => null,
        };
        if (nuspec is null)
        {
            return null;
        }

        Assert.False(string.Equals(good, nuspec, StringComparison.Ordinal), refusal + " changes nothing");
        return r => r.Nupkg["Uicheck.Testing.nuspec"] = Bytes(nuspec);
    }

    private static Action<Release>? ZipChange(string refusal)
    {
        const string ByteCase = "template-byte-";
        if (refusal.StartsWith(ByteCase, StringComparison.Ordinal))
        {
            // The byte before the last line end of the file ('>' in each of the five) becomes a space.
            string entry = "parked-template/" + refusal[ByteCase.Length..];
            return r =>
            {
                byte[] changed = [.. r.Zip[entry]];
                Assert.Equal((byte)'>', changed[^2]);
                changed[^2] = (byte)' ';
                r.Zip[entry] = changed;
            };
        }

        return refusal switch
        {
            "zip-pdb" => r => r.Zip["uicheck.pdb"] = Bytes("x"),
            "zip-nunit" => r => r.Zip["nunit.framework.dll"] = Bytes("x"),
            "zip-testing" => r => r.Zip["Uicheck.Testing.dll"] = Bytes("x"),
            "zip-extra-top" => r => r.Zip["extra.txt"] = Bytes("x"),
            "zip-extra-top-dll" => r => r.Zip["Newtonsoft.Json.dll"] = Bytes("MZ"),
            "zip-linux-node" => r => r.Zip[".playwright/node/linux_x64/node"] = Bytes("ELF"),
            "zip-case-variant" => r => Rename(r, "playwright.ps1", "Playwright.ps1"),
            "zip-case-variant-folder" => r => r.Zip[".playwright/node/Win32_x64/node.dll"] = Bytes("MZ"),
            "zip-two-outside" => r => Add(r, "extra.txt", ".playwright/node/darwin_arm64/node"),
            "template-globstar" => r => Replace(r, "parked-template/Parked.csproj", "parked/*.cs", "parked/**/*.cs"),
            "template-import" => r => Replace(
                r, "parked-template/Parked.csproj", "</Project>", "  <Import Project=\"extra.props\" />\n</Project>"),
            "template-third-source" => r => Replace(
                r,
                "parked-template/nuget.config",
                "    <clear />\n",
                "    <clear />\n    <add key=\"other\" value=\"https://example.invalid/v3/index.json\" />\n"),
            "template-no-targets" => r => _ = r.Zip.Remove("parked-template/Directory.Build.targets"),
            "template-extra" => r => r.Zip["parked-template/Directory.Build.rsp"] = Bytes("-p:X=1\n"),
            "template-extra-other-case" => r => r.Zip["Parked-Template/Directory.Build.rsp"] = Bytes("-p:X=1\n"),
            _ => null,
        };
    }

    // The cases of the hash file rewrite it after the good one was written.
    private void BreakHashFile(string refusal)
    {
        string[] lines = File.ReadAllLines(HashPath);
        string[]? broken = refusal switch
        {
            "hash-one-line" => [lines[0]],
            "hash-three-lines" => [lines[0], lines[1], lines[1]],
            "hash-wrong" => [new string('0', 64) + "  " + ZipName, lines[1]],
            "hash-name-with-path" => [lines[0][..64] + "  sub/" + ZipName, lines[1]],
            _ => null,
        };
        if (broken is null)
        {
            return;
        }

        File.WriteAllText(HashPath, string.Join('\n', broken) + "\n");
    }

    private static void Replace(Release release, string entry, string oldText, string newText)
    {
        string text = Encoding.UTF8.GetString(release.Zip[entry]);
        Assert.Contains(oldText, text, StringComparison.Ordinal);
        release.Zip[entry] = Bytes(text.Replace(oldText, newText, StringComparison.Ordinal));
    }

    private static void Add(Release release, params string[] names)
    {
        foreach (string name in names)
        {
            release.Zip[name] = Bytes("x");
        }
    }

    private static void Rename(Release release, string from, string to)
    {
        release.Zip[to] = release.Zip[from];
        _ = release.Zip.Remove(from);
    }

    // The core-properties part of the good release under another name.
    private static void RenameCoreProperties(Release release, string name)
    {
        release.Nupkg[CorePropertiesFolder + name] = release.Nupkg[CorePropertiesFolder + HexCoreProperties];
        _ = release.Nupkg.Remove(CorePropertiesFolder + HexCoreProperties);
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    // A symbolic link made by VMS (host 2 in the central directory): zipinfo shows the protections of VMS, not the
    // type `l`, and unzip on Linux still makes the link. The check after unpacking catches it.
    private static void VmsSymlink(Release release)
    {
        release.ZipLinks.Add("link.dll");
        release.ZipPatch = zip => zip[CentralHeader(zip, "link.dll") + 5] = 2;
    }

    private static byte[] OneByteOff(byte[] content)
    {
        byte[] changed = [.. content];
        changed[^1] ^= 0x01;
        return changed;
    }

    // A release that passes: the executable of this build with the files its deps.json names, the Windows parts
    // the script only lists, the five files of scripts/parked-template.sh, and a package of the parts, a
    // Uicheck.Testing.dll and the Uicheck.Core.dll and Uicheck.Acuui.dll of the zip.
    private async Task<Release> GoodAsync()
    {
        // Every test of the class makes a release first and runs the script in bash: none runs without it. The script
        // reads Linux paths (it refuses a backslash in the release folder and the checkout) and the tools of Linux.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux paths");
        ChildRun.SkipUnlessShell("bash");
        Release release = new();
        foreach (string file in AppFiles(_uicheck))
        {
            release.Zip[file] = await File.ReadAllBytesAsync(Path.Combine(_uicheck, file), TestContext.Current.CancellationToken);
        }

        release.Zip["uicheck.exe"] = Bytes("MZ");
        release.Zip["playwright.ps1"] = Bytes("# playwright");
        release.Zip[".playwright/package/package.json"] = Bytes("{}");
        release.Zip[".playwright/package/cli.js"] = Bytes("//");
        release.Zip[".playwright/node/win32_x64/node.exe"] = Bytes("MZ");
        release.Zip[".playwright/node/LICENSE"] = Bytes("licence");
        string template = Path.Combine(_scratch, "template");
        await ParkedTemplate.WriteAsync(_repository, _packageVersion, template);
        foreach (string name in ParkedTemplate.FileNames)
        {
            release.Zip["parked-template/" + name] =
                await File.ReadAllBytesAsync(Path.Combine(template, name), TestContext.Current.CancellationToken);
        }

        release.Nupkg["[Content_Types].xml"] = Bytes("<Types />");
        release.Nupkg["_rels/.rels"] = Bytes("<Relationships />");
        release.Nupkg[CorePropertiesFolder + HexCoreProperties] = Bytes("<coreProperties />");
        release.Nupkg["Uicheck.Testing.nuspec"] = Bytes(Nuspec(_packageVersion));
        release.Nupkg["lib/net10.0/Uicheck.Testing.dll"] = Bytes("MZ");
        release.Nupkg["lib/net10.0/Uicheck.Core.dll"] = release.Zip["Uicheck.Core.dll"];
        release.Nupkg["lib/net10.0/Uicheck.Acuui.dll"] = release.Zip["Uicheck.Acuui.dll"];
        return release;
    }

    // The files of the executable: uicheck.dll, its deps.json and runtimeconfig.json, and every runtime asset its
    // deps.json names (the host refuses to start without them). No resource asset: the publish of release.sh keeps
    // the English satellites only (SatelliteResourceLanguages=en), so the real zip has no <locale>/ folder, and the
    // allow-list of the script refuses one; the host starts without them.
    private static List<string> AppFiles(string output)
    {
        List<string> files = ["uicheck.dll", "uicheck.deps.json", "uicheck.runtimeconfig.json"];
        using JsonDocument deps = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "uicheck.deps.json")));
        foreach (JsonProperty target in deps.RootElement.GetProperty("targets").EnumerateObject())
        {
            foreach (JsonProperty library in target.Value.EnumerateObject())
            {
                if (library.Value.TryGetProperty("runtime", out JsonElement runtime))
                {
                    files.AddRange(runtime.EnumerateObject().Select(asset => Path.GetFileName(asset.Name)));
                }
            }
        }

        return [.. files.Distinct(StringComparer.Ordinal)];
    }

    private string Nuspec(string version, params (string Id, string Version)[] extra)
    {
        StringBuilder nuspec = new();
        nuspec.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n")
            .Append("<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\">\n")
            .Append("  <metadata>\n")
            .Append("    <id>Uicheck.Testing</id>\n")
            .Append("    <version>").Append(version).Append("</version>\n")
            .Append("    <authors>sy11a</authors>\n")
            .Append("    <dependencies>\n")
            .Append("      <group targetFramework=\"net10.0\">\n");
        (string, string)[] declared =
        [
            ("Microsoft.Playwright", ParkedTemplate.Pin(_repository, "Microsoft.Playwright")),
            ("Microsoft.Playwright.NUnit", ParkedTemplate.Pin(_repository, "Microsoft.Playwright.NUnit")),
            ("NUnit", ParkedTemplate.Pin(_repository, "NUnit")),
            .. extra,
        ];
        foreach ((string id, string pin) in declared)
        {
            nuspec.Append(CultureInfo.InvariantCulture, $"        <dependency id=\"{id}\" version=\"{pin}\" exclude=\"Build,Analyzers\" />\n");
        }

        nuspec.Append("      </group>\n").Append("    </dependencies>\n").Append("  </metadata>\n").Append("</package>\n");
        return nuspec.ToString();
    }

    // Writes the zip, the package and the good hash file over both into a folder.
    private void Write(Release release, string folder)
    {
        string zip = Path.Combine(folder, ZipName);
        string nupkg = Path.Combine(folder, NupkgName);
        File.WriteAllBytes(zip, Archive(release.Zip, release.ZipLinks, release.ZipPatch));
        File.WriteAllBytes(nupkg, Archive(release.Nupkg, release.NupkgLinks, release.NupkgPatch));
        File.WriteAllText(
            Path.Combine(folder, HashName),
            Hash(zip) + "  " + ZipName + "\n" + Hash(nupkg) + "  " + NupkgName + "\n");
    }

    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    // The entries in sorted order; a link entry is a symbolic link of Unix (S_IFLNK, 0777) to a sibling name.
    // The patch changes the written bytes (the hash file is made after it).
    private static byte[] Archive(SortedDictionary<string, byte[]> entries, List<string> links, Action<byte[]>? patch)
    {
        using MemoryStream stream = new();
        using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using Stream entryStream = entry.Open();
                entryStream.Write(content);
            }

            foreach (string name in links)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.NoCompression);
                entry.ExternalAttributes = unchecked((int)0xA1FF_0000);
                using Stream entryStream = entry.Open();
                entryStream.Write(Bytes("uicheck.dll"));
            }
        }

        byte[] bytes = stream.ToArray();
        patch?.Invoke(bytes);
        return bytes;
    }

    // The offset of the central directory header of an entry. The archives here have no comment, so the end
    // record is the last 22 bytes.
    private static int CentralHeader(byte[] zip, string name)
    {
        int end = zip.Length - 22;
        Assert.Equal(EndRecordSignature, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end)));
        int offset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 16)));
        while (BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(offset)) == CentralHeaderSignature)
        {
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(offset + 28));
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(offset + 30));
            int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(offset + 32));
            if (Encoding.UTF8.GetString(zip, offset + 46, nameLength) == name)
            {
                return offset;
            }

            offset += 46 + nameLength + extraLength + commentLength;
        }

        throw new InvalidOperationException("no central directory header of " + name);
    }

    // Runs the script as a child of the test; the process tree is killed on the time limit.
    private async Task<(int Code, string Output)> VerifyAsync(
        string script, string hashPath, IReadOnlyDictionary<string, string?>? extra = null)
    {
        Dictionary<string, string?> environment = new(StringComparer.Ordinal)
        {
            ["DOTNET_NOLOGO"] = "1",
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        };
        foreach ((string name, string? value) in extra ?? new Dictionary<string, string?>(StringComparer.Ordinal))
        {
            environment[name] = value;
        }

        Assert.SkipWhen(OperatingSystem.IsWindows(), "the script runs in bash on Linux paths");
        ChildRun.SkipUnlessShell("bash");
        ChildRun.Result result = await ChildRun.RunAsync("bash", [script, hashPath], _scratch, environment, _limit);
        return (result.Code, result.Output);
    }

    private sealed class Release
    {
        public SortedDictionary<string, byte[]> Zip { get; } = [with(StringComparer.Ordinal)];

        public SortedDictionary<string, byte[]> Nupkg { get; } = [with(StringComparer.Ordinal)];

        public List<string> ZipLinks { get; } = [];

        public List<string> NupkgLinks { get; } = [];

        public Action<byte[]>? ZipPatch { get; set; }

        public Action<byte[]>? NupkgPatch { get; set; }
    }
}
