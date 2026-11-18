using System.Text.Json;
using Xunit;

namespace Uicheck.Cli.Tests;

// A word that starts with '@' is a plain word, never the name of a response file (issue #148): a top-level command, a step
// of do and the value of a top-level option reach the host (or the check of the command line) as the word itself, and the
// content of the file it names is never read. The file holds one word that would pass every check, so that a read of it
// would change the answer: the host would get the word of the file instead of the '@' word.
[Collection("console")]
public sealed class ResponseFileTests
{
    // The content of the file: a plain word, a valid target and a valid session name.
    private const string Secret = "uicheck-secret-4711";

    [Fact]
    public async Task Open_WordNamingAFile_ReachesTheHostAsThatWordAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory();
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StatePath, "default");
        string word = "@" + WriteWords(sandbox);

        (int code, string output, string error) = sandbox.Run("open", word);

        Assert.Equal((0, word + " loaded\n", string.Empty), (code, output, error));
        Assert.Equal(["default open " + word], host.Requests);
        AssertNeverRead(output, error, host);
    }

    [Fact]
    public async Task Do_StepWordNamingAFile_ReachesTheHostAsThatWordAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory();
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StatePath, "default");
        string word = "@" + WriteWords(sandbox);

        // Single quotes keep the word as it is for the step splitter (the backslashes of a Windows path too).
        (int code, string output, string error) = sandbox.Run("do", "open '" + word + "'");

        Assert.Equal((0, word + " loaded\n", string.Empty), (code, output, error));
        Assert.Equal(["default open " + word], host.Requests);
        AssertNeverRead(output, error, host);
    }

    // The value of --session is the word itself: '@' and '/' make no session name, so the command is refused with exit 2
    // and the host gets nothing (the word of the file would have been a valid session).
    [Fact]
    public async Task SessionValueNamingAFile_IsThatWordAndRefusedAsync()
    {
        using CliSandbox sandbox = new();
        sandbox.MakeStateDirectory();
        await using FakeHost host = await FakeHost.StartAsync(sandbox.StatePath, "default");
        string word = "@" + WriteWords(sandbox);

        (int code, string output, string error) = sandbox.Run("--session", word, "open", "SO301000");

        Assert.Equal((2, "bad session name\n", string.Empty), (code, output, error));
        Assert.Empty(host.Requests);
        AssertNeverRead(output, error, host);
    }

    // The plan file of plan run (outside the pipeline since #151) is the word itself: no file of that name, so it is not
    // read. Read as a response file, the word would name a plan that is refused for another reason.
    [Fact]
    public void PlanRun_FileWordNamingAFile_IsThatWord()
    {
        using CliSandbox sandbox = new();
        string plan = Path.Combine(sandbox.Root, "intent.json");
        File.WriteAllText(plan, "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"steps\":[{\"id\":\"s7\",\"intent\":\"pick one\"}]}");
        string words = Path.Combine(sandbox.Root, "words.rsp");
        File.WriteAllText(words, plan + "\n");

        (int code, string output, string error) = sandbox.Run("plan", "run", "@" + words);

        // "@/..." is a relative path below a directory "@" that is not there; "@C:\..." is no valid path on Windows.
        string why = OperatingSystem.IsWindows() ? "IOException" : "DirectoryNotFoundException";
        Assert.Equal((2, "plan refused: plan file not read: " + why + "\n", string.Empty), (code, output, error));
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // A plan field that names a file is still refused whole (exit 2), and the file is not read.
    [Fact]
    public void PlanRun_FieldNamingAFile_IsRefusedWithExitTwo()
    {
        using CliSandbox sandbox = new();
        string word = "@" + WriteWords(sandbox);
        string plan = Path.Combine(sandbox.Root, "plan.json");
        File.WriteAllText(
            plan,
            "{\"contract\":\"uicheck-plan/1\",\"id\":\"p1\",\"site\":\"lab\",\"steps\":[{\"id\":\"s1\",\"cmd\":\"get\",\"addr\":"
            + JsonSerializer.Serialize(word) + "}]}");

        (int code, string output, string error) = sandbox.Run("plan", "run", plan);

        Assert.Equal((2, "plan refused: step s1: a field may not start with '@'\n", string.Empty), (code, output, error));
        Assert.DoesNotContain(Secret, output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(sandbox.StateRoot));
    }

    // The file of command words: one word, then a comment line, as a response file would hold them.
    private static string WriteWords(CliSandbox sandbox)
    {
        string path = Path.Combine(sandbox.Root, "words.rsp");
        File.WriteAllText(path, Secret + "\n# " + Secret + "\n");
        return path;
    }

    private static void AssertNeverRead(string output, string error, FakeHost host)
    {
        Assert.DoesNotContain(Secret, output, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, error, StringComparison.Ordinal);
        Assert.DoesNotContain(host.Requests, request => request.Contains(Secret, StringComparison.Ordinal));
    }
}
