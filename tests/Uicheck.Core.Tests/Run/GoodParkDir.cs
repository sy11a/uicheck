using Uicheck.Core.Output;
using Uicheck.Core.Run;
using Uicheck.Core.Tests.Output;
using Xunit;

namespace Uicheck.Core.Tests.Run;

// One test's parkDir that passes the guard: the five files of the template as the generator writes them (literal
// text, ParkedTemplateText), a lock file, the folder source packages/ with one small fake package, and parked/ with
// two tests and two baselines. A test changes one thing and looks at the answer. The temp root lies outside the
// repository; the build folders of the copy go to build/ beside the parkDir.
internal sealed class GoodParkDir : IDisposable
{
    // The text planted in every changed value and name: no refusal may hold it.
    public const string Marker = "PlantedMarker";

    // A CamelCase name of 40 characters outside every vocabulary; it holds the marker.
    public const string UnknownName = "PlantedMarkerNameThatNoListHoldsAtAllXyz";

    public const string Version = "1.2.3";

    public const string LockText = "{\n  \"version\": 1,\n  \"dependencies\": {}\n}\n";

    public const string Package = "packages/Uicheck.Testing.1.2.3.nupkg";

    private readonly TempDirectory _temp = new();

    public GoodParkDir()
    {
        _ = Directory.CreateDirectory(ParkDir);
        _ = Directory.CreateDirectory(BuildRoot);
        foreach (string name in ParkedTemplateText.FileNames)
        {
            Write(name, ParkedTemplateText.Text(name, Version));
        }

        Write("packages.lock.json", LockText);
        WriteBytes(Package, [0x50, 0x4B, 0x03, 0x04, 1, 2, 3]);
        Write("parked/One.cs", "namespace Parked;\n\npublic sealed class One\n{\n}\n");
        Write("parked/Two.cs", "namespace Parked;\n\npublic sealed class Two\n{\n}\n");
        WriteBytes("parked/One.step7.verified.png", [0x89, 0x50, 0x4E, 0x47, 9, 9]);
        Write("parked/One.tree.verified.yml", "- button \"Save\"\n");
    }

    public string Root => _temp.Path;

    public string ParkDir => Path.Combine(Root, "park");

    // An existing directory beside the parkDir, the parent of the build folders.
    public string BuildRoot => Path.Combine(Root, "build");

    // The whole path of a file of the parkDir, from its relative path with '/'.
    public string PathOf(string relative) => Path.Combine(ParkDir, relative.Replace('/', Path.DirectorySeparatorChar));

    public void Write(string relative, string text) => WriteBytes(relative, System.Text.Encoding.UTF8.GetBytes(text));

    public void WriteBytes(string relative, byte[] bytes)
    {
        string path = PathOf(relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    // A sparse file of the size.
    public void WriteSparse(string relative, long bytes)
    {
        string path = PathOf(relative);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using FileStream file = new(path, FileMode.Create);
        file.SetLength(bytes);
    }

    public string Read(string relative) => File.ReadAllText(PathOf(relative));

    // Replaces the one occurrence of the old text in the file.
    public void Replace(string relative, string old, string replacement)
    {
        string text = Read(relative);
        int first = text.IndexOf(old, StringComparison.Ordinal);
        Assert.True(first >= 0, "not in " + relative + ": " + old);
        Assert.True(text.IndexOf(old, first + 1, StringComparison.Ordinal) < 0, "twice in " + relative + ": " + old);
        Write(relative, string.Concat(text.AsSpan(0, first), replacement, text.AsSpan(first + old.Length)));
    }

    public void Delete(string relative) => File.Delete(PathOf(relative));

    // The answer of the guard; owner null proves the owner by the mode.
    public Answer? Check(Uicheck.Core.Host.IStateDirectoryOwner? owner = null) => ParkProjectGuard.Check(ParkDir, owner);

    // The guard refuses with exactly this reason, with the usage code, and the line holds no marker and no path.
    public void AssertRefused(string reason, Uicheck.Core.Host.IStateDirectoryOwner? owner = null) =>
        AssertRefusal(Check(owner), reason);

    public void AssertRefusal(Answer? answer, string reason)
    {
        Assert.NotNull(answer);
        Assert.Equal("test project refused: " + reason, answer.Line);
        Assert.Equal(ExitCode.Usage, answer.Code);
        AssertClean(answer.Line);
    }

    public void AssertClean(string line)
    {
        Assert.DoesNotContain(Marker, line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Root, line, StringComparison.Ordinal);
        Assert.DoesNotContain("/", line, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", line, StringComparison.Ordinal);
    }

    public void Dispose() => _temp.Dispose();
}
