using Uicheck.Core.Park;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// ParkFile.IsLink looks once at the entry: a missing entry is never a link, a symbolic link (to a file, to a
// directory, dangling) is one, a plain file or directory is not.
public sealed class ParkFileTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public ParkFileTests() => Directory.CreateDirectory(_temp.Path);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void IsLink_AMissingPath_IsFalse() => Assert.False(ParkFile.IsLink(Path.Combine(_temp.Path, "missing")));

    [Fact]
    public void IsLink_APathUnderAMissingDirectory_IsFalse() =>
        Assert.False(ParkFile.IsLink(Path.Combine(_temp.Path, "missing", "entry")));

    [Fact]
    public void IsLink_APlainFile_IsFalse()
    {
        string path = Path.Combine(_temp.Path, "plain.txt");
        File.WriteAllText(path, "plain");

        Assert.False(ParkFile.IsLink(path));
    }

    [Fact]
    public void IsLink_APlainDirectory_IsFalse()
    {
        string path = Path.Combine(_temp.Path, "plain");
        _ = Directory.CreateDirectory(path);

        Assert.False(ParkFile.IsLink(path));
    }

    [Fact]
    public void IsLink_ASymbolicLinkToAFile_IsTrue()
    {
        string target = Path.Combine(_temp.Path, "target.txt");
        File.WriteAllText(target, "target");
        string link = Path.Combine(_temp.Path, "link.txt");
        CreateLinkOrSkip(() => File.CreateSymbolicLink(link, target));

        Assert.True(ParkFile.IsLink(link));
    }

    [Fact]
    public void IsLink_ASymbolicLinkToADirectory_IsTrue()
    {
        string target = Path.Combine(_temp.Path, "target");
        _ = Directory.CreateDirectory(target);
        string link = Path.Combine(_temp.Path, "link");
        CreateLinkOrSkip(() => Directory.CreateSymbolicLink(link, target));

        Assert.True(ParkFile.IsLink(link));
    }

    [Fact]
    public void IsLink_ADanglingSymbolicLinkToAFile_IsTrue()
    {
        string link = Path.Combine(_temp.Path, "dangling.txt");
        CreateLinkOrSkip(() => File.CreateSymbolicLink(link, Path.Combine(_temp.Path, "nowhere.txt")));

        Assert.True(ParkFile.IsLink(link));
    }

    [Fact]
    public void IsLink_ADanglingSymbolicLinkToADirectory_IsTrue()
    {
        string link = Path.Combine(_temp.Path, "dangling");
        CreateLinkOrSkip(() => Directory.CreateSymbolicLink(link, Path.Combine(_temp.Path, "nowhere")));

        Assert.True(ParkFile.IsLink(link));
    }

    // The regression of the parallel ask filings: a path that is missing at one call and a directory at the next is
    // no link at either call, so no state of the first look leaks into the second.
    [Fact]
    public void IsLink_APathMissingThenMadeADirectory_IsFalseBothTimes()
    {
        string path = Path.Combine(_temp.Path, "asks");

        bool beforeIsLink = ParkFile.IsLink(path);
        _ = Directory.CreateDirectory(path);
        bool afterIsLink = ParkFile.IsLink(path);

        Assert.False(beforeIsLink);
        Assert.False(afterIsLink);
    }

    // Windows makes a symbolic link only with a privilege (or developer mode); without it the test is skipped.
    private static void CreateLinkOrSkip(Func<FileSystemInfo> create)
    {
        try
        {
            _ = create();
        }
        catch (Exception exception) when (
            OperatingSystem.IsWindows() && exception is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("symbolic links need a privilege on Windows");
        }
    }
}
