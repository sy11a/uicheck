using Uicheck.Core.Run;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// Where a run finds dotnet: DOTNET_HOST_PATH when it names a file by a whole path, else the first whole PATH entry
// whose dotnet (and the file its links end on) lies outside the parkDir, the state directory and the current one.
public sealed class DotnetLocatorTests : IDisposable
{
    private readonly RunWorld _world = new();

    public void Dispose() => _world.Dispose();

    private string Name => Path.GetFileName(_world.Dotnet);

    private string? Find() =>
        DotnetLocator.Find(_world.Environment, [_world.Park.ParkDir, _world.State, _world.Work]);

    // A folder of the world with a stand-in dotnet in it.
    private string WithDotnet(string folder)
    {
        _ = Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Name), "x");
        return folder;
    }

    [Fact]
    public void Find_AWholePathEntry_IsTakenWithItsDotnet() => Assert.Equal(_world.Dotnet, Find());

    [Fact]
    public void Find_OnlyRelativeOrEmptyEntries_FindsNothing()
    {
        _ = WithDotnet(Path.Combine(_world.Work, "bin"));
        _world.Environment["PATH"] = string.Join(Path.PathSeparator, "bin", string.Empty, Path.Combine(".", "bin"), Path.Combine("..", "bin"));

        Assert.Null(Find());
    }

    [Fact]
    public void Find_NoPath_FindsNothing()
    {
        _world.Environment.Remove("PATH");

        Assert.Null(Find());
    }

    [Theory]
    [InlineData("park")]
    [InlineData("state")]
    [InlineData("work")]
    public void Find_AnEntryInsideAnExcludedDirectory_IsSkippedForTheNext(string where)
    {
        string inside = where switch
        {
            "park" => WithDotnet(Path.Combine(_world.Park.ParkDir, "tools")),
            "state" => WithDotnet(Path.Combine(_world.State, "x")),
            _ => WithDotnet(_world.Work),
        };
        _world.Environment["PATH"] = inside + Path.PathSeparator + _world.Bin;

        Assert.Equal(_world.Dotnet, Find());

        _world.Environment["PATH"] = inside;
        Assert.Null(Find());
    }

    [Fact]
    public void Find_ADotnetThatIsALinkIntoTheParkDir_IsSkipped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link needs a right on Windows");
        string target = Path.Combine(WithDotnet(Path.Combine(_world.Park.ParkDir, "tools")), Name);
        string outside = Directory.CreateDirectory(Path.Combine(_world.Park.Root, "linked")).FullName;
        _ = File.CreateSymbolicLink(Path.Combine(outside, Name), target);

        _world.Environment["PATH"] = outside;
        Assert.Null(Find());

        _world.Environment["PATH"] = outside + Path.PathSeparator + _world.Bin;
        Assert.Equal(_world.Dotnet, Find());
    }

    [Fact]
    public void Find_ALinkThroughALinkIntoTheParkDir_IsSkipped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a link needs a right on Windows");
        string target = Path.Combine(WithDotnet(Path.Combine(_world.Park.ParkDir, "tools")), Name);
        string middle = Directory.CreateDirectory(Path.Combine(_world.Park.Root, "middle")).FullName;
        _ = File.CreateSymbolicLink(Path.Combine(middle, Name), target);
        string outside = Directory.CreateDirectory(Path.Combine(_world.Park.Root, "linked")).FullName;
        _ = File.CreateSymbolicLink(Path.Combine(outside, Name), Path.Combine(middle, Name));

        _world.Environment["PATH"] = outside;

        Assert.Null(Find());
    }

    [Fact]
    public void Find_AHostPathThatNamesAFile_IsTakenAsItIs()
    {
        string host = Path.Combine(WithDotnet(Path.Combine(_world.Park.Root, "host")), Name);
        _world.Environment["DOTNET_HOST_PATH"] = host;

        Assert.Equal(host, Find());
    }

    [Theory]
    [InlineData("relative")]
    [InlineData("missing")]
    [InlineData("directory")]
    [InlineData("empty")]
    public void Find_AHostPathThatIsNoWholePathToAFile_IsIgnored(string kind)
    {
        _ = WithDotnet(Path.Combine(_world.Work, "host"));
        _world.Environment["DOTNET_HOST_PATH"] = kind switch
        {
            "relative" => Path.Combine("host", Name),
            "missing" => Path.Combine(_world.Park.Root, "nowhere", Name),
            "directory" => _world.Bin,
            _ => string.Empty,
        };

        Assert.Equal(_world.Dotnet, Find());

        _world.Environment.Remove("PATH");
        Assert.Null(Find());
    }
}
