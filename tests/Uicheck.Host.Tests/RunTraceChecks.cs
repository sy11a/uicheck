using System.Globalization;
using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Host.Tests;

// The checks of RunChildTests on what a run with the real child leaves on disk: the trace the failed parked test
// keeps in traces/, and a picture of a folder (the parkDir) to show that nothing in it changed.
internal static class RunTraceChecks
{
    // The path of the trace the failed parked test OpenBad keeps.
    public static string BadTrace(string run) =>
        Path.Combine(RunDirectory.TracesDirectory(run), "OpenBad.OpenBadAsync.zip");

    // The trace of the failed test, <run>/traces/OpenBad.OpenBadAsync.zip, a file (no link) for the user alone, a zip
    // with a .trace entry; the passed test left none, so it is the one entry of traces/. Only the count of the entries
    // goes to the output, never their content.
    [SupportedOSPlatform("linux")]
    public static void AssertTraces(string run, string? tracesDirectory, ITestOutputHelper output)
    {
        string traces = RunDirectory.TracesDirectory(run);
        Assert.Equal(traces, tracesDirectory);
        string zip = BadTrace(run);
        Assert.True(File.Exists(zip), "no trace of the failed test");
        Assert.Equal([zip], Directory.EnumerateFileSystemEntries(traces), StringComparer.Ordinal);
        Assert.False(File.Exists(Path.Combine(traces, "OpenGood.OpenGoodAsync.zip")));
        Assert.Null(new FileInfo(zip).LinkTarget);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(zip));

        using ZipArchive archive = ZipFile.OpenRead(zip);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"the trace of OpenBad: {archive.Entries.Count} entries"));
        Assert.Contains(archive.Entries, entry => entry.FullName.EndsWith(".trace", StringComparison.Ordinal));
    }

    // Every entry under a folder, one line each in the order of its relative path: the path, then the target of a
    // link, else the size and the SHA-256 of a file, else "dir"; then its mode.
    [SupportedOSPlatform("linux")]
    public static string Snapshot(string root)
    {
        return string.Join(
            '\n',
            Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path) + " " + Describe(path) + " " + File.GetUnixFileMode(path).ToString())
                .Order(StringComparer.Ordinal));
    }

    // What one entry is: a link, a file or a folder.
    private static string Describe(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (info.LinkTarget is { } target)
        {
            return "link " + target;
        }

        return info is FileInfo file
            ? string.Create(CultureInfo.InvariantCulture, $"file {file.Length} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}")
            : "dir";
    }
}
