using System.Reflection;
using Xunit;

namespace Uicheck.Host.Tests;

// skill install of the built uicheck.dll over a FIFO at the target (decision 0002 B9): statx tells it is no regular
// file, so it is never opened (an open would wait for a writer) or replaced, even with --force. mkfifo and the tool
// run as child processes: large (R-025).
public sealed class SkillInstallChildTests : IDisposable
{
    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(1);

    private readonly string _root = Directory.CreateTempSubdirectory("uicheck-skill-fifo-").FullName;

    public void Dispose()
    {
        if (!Directory.Exists(_root))
        {
            return;
        }

        Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkillInstall_FifoAtTarget_IsNoRegularFileAndStaysAsync(bool force)
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "mkfifo and statx on Linux");
        string target = Path.Combine(_root, "uicheck", "SKILL.md");
        _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Dictionary<string, string?> environment = [with(StringComparer.Ordinal)];
        ChildRun.Result made = await ChildRun.RunAsync("mkfifo", ["-m", "600", target], _root, environment, _limit);
        Assert.True(made.Code is 0, made.Output);

        string[] arguments = [Path.Combine(UicheckOutputDir(), "uicheck.dll"), "skill", "install", "--claude", "--dir", _root];
        ChildRun.Result result = await ChildRun.RunAsync(
            "dotnet", force ? [.. arguments, "--force"] : arguments, _root, environment, _limit);

        Assert.Equal(2, result.Code);
        Assert.Equal("skill target is no regular file: " + target + "\n", result.Output);
        Assert.Equal([target], Directory.GetFileSystemEntries(Path.GetDirectoryName(target)!));
        Assert.Equal(0, new FileInfo(target).Length);
        Assert.False(File.GetAttributes(target).HasFlag(FileAttributes.Directory));
    }

    // Where the referenced project built uicheck.dll (the metadata of the project file).
    private static string UicheckOutputDir()
    {
        foreach (AssemblyMetadataAttribute metadata in typeof(SkillInstallChildTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (metadata.Key is "UicheckOutputDir" && metadata.Value is { } value)
            {
                return value;
            }
        }

        throw new InvalidOperationException("UicheckOutputDir metadata is missing");
    }
}
