using System.Globalization;
using System.Text;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Core.Tests;

// The core never knows Acumatica (decision 0002 B3): a source scan, so the boundary cannot erode quietly.
public sealed class CoreBoundaryTests
{
    private static readonly string[] _forbiddenWords = ["Acumatica", "acuui", "ScreenID"];

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Uicheck.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Uicheck.slnx was not found above " + AppContext.BaseDirectory);
    }

    private static string CoreDirectory() =>
        Path.Combine(FindRepositoryRoot(), "src", typeof(ISiteLayer).Assembly.GetName().Name!);

    [Fact]
    public void CoreAssembly_ReferencesNoUicheckAssembly()
    {
        string[] ours = [.. typeof(ISiteLayer).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(n => n.StartsWith("Uicheck.", StringComparison.Ordinal)),];

        Assert.Empty(ours);
    }

    [Fact]
    public void CoreSources_DoNotMentionAcumaticaTerms()
    {
        string coreDirectory = CoreDirectory();
        char separator = Path.DirectorySeparatorChar;
        string obj = $"{separator}obj{separator}";
        string bin = $"{separator}bin{separator}";
        string[] files = Array.FindAll(
            Directory.GetFiles(coreDirectory, "*.cs", SearchOption.AllDirectories),
            f => !f.Contains(obj, StringComparison.Ordinal) && !f.Contains(bin, StringComparison.Ordinal));

        Assert.NotEmpty(files);

        StringBuilder violations = new();
        foreach (string file in files)
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                foreach (string word in _forbiddenWords)
                {
                    if (lines[i].Contains(word, StringComparison.OrdinalIgnoreCase))
                    {
                        violations.AppendLine(CultureInfo.InvariantCulture,
                            $"{Path.GetRelativePath(coreDirectory, file)}:{i + 1}: contains '{word}'");
                    }
                }
            }
        }

        Assert.True(violations.Length is 0, "The core must not mention Acumatica:" + Environment.NewLine + violations);
    }

    [Fact]
    public void CoreMarkdownTexts_DoNotMentionAcumaticaTerms()
    {
        string coreDirectory = CoreDirectory();
        char separator = Path.DirectorySeparatorChar;
        string obj = $"{separator}obj{separator}";
        string bin = $"{separator}bin{separator}";
        string[] files = Array.FindAll(
            Directory.GetFiles(coreDirectory, "*.md", SearchOption.AllDirectories),
            f => !f.Contains(obj, StringComparison.Ordinal) && !f.Contains(bin, StringComparison.Ordinal));

        Assert.NotEmpty(files);

        string[] violations = [.. files.SelectMany(file => _forbiddenWords
            .Where(word => File.ReadAllText(file).Contains(word, StringComparison.OrdinalIgnoreCase))
            .Select(word => $"{Path.GetRelativePath(coreDirectory, file)}: contains '{word}'")),];

        Assert.True(violations.Length is 0, "The core texts must not mention Acumatica:" + string.Join('\n', violations));
    }

    [Fact]
    public void CoreProject_HasNoProjectReference()
    {
        string project = File.ReadAllText(Path.Combine(CoreDirectory(), "Uicheck.Core.csproj"));

        Assert.DoesNotContain("ProjectReference", project, StringComparison.Ordinal);
    }
}
