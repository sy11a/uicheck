using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace Uicheck.Cli.Tests;

// The start of the host on Windows. The command line is plain text and is checked on every OS: against spellings
// derived from the split rules of the C runtime and CommandLineToArgvW, and by splitting it again with a reference
// splitter of those rules. The start itself runs on Windows only: a child started with an inheritable pipe handle in
// this process does not hold that handle. With no other test of the assembly running: a process started elsewhere in
// this process while the pipe exists would inherit its write end and keep the read waiting.
[Collection(AloneSerial.Name)]
public sealed class WindowsHostStartTests
{
    private const string Program = @"C:\uicheck\uicheck.exe";

    // Arguments whose quoting a careless writer gets wrong: white space, quotes, backslashes before a quote or at the
    // end, empty words, and backslashes that must stay as they are.
    private static readonly string[][] _nasty =
    [
        [],
        [string.Empty],
        [string.Empty, string.Empty, string.Empty],
        ["a", string.Empty, "b"],
        [" "],
        ["\t"],
        ["a b"],
        ["a\tb"],
        ["\""],
        ["\"\""],
        ["a\"b"],
        ["a\"\"b"],
        ["say \"hi\""],
        ["\\"],
        ["\\\\"],
        ["\\\""],
        ["\\\\\""],
        ["a\\"],
        ["a \\"],
        ["a b\\\\"],
        ["a\\\\ "],
        ["x\\\"y"],
        ["a\\\"b c"],
        ["\" \\"],
        [@"C:\dir\"],
        [@"C:\Program Files\"],
        [@"\\server\share\my dir\file.txt"],
        [@"\\server\share\"],
        ["--site=a b"],
        ["é ü"],
        ["line\nbreak"],
        ["host", "--site", @"C:\Users\some one\state\lab\", "--detached"],
    ];

    public static TheoryData<int> NastyRows => [.. Enumerable.Range(0, _nasty.Length)];

    [Fact]
    public void CommandLine_NoArguments_IsTheQuotedProgramAlone() =>
        Assert.Equal("\"" + Program + "\"", WindowsHostStart.CommandLine(Program, []));

    [Fact]
    public void CommandLine_PlainArguments_StayBare()
    {
        Assert.Equal(
            "\"" + Program + "\" host --site lab --detached",
            WindowsHostStart.CommandLine(Program, ["host", "--site", "lab", "--detached"]));
    }

    [Fact]
    public void CommandLine_ProgramWithSpaces_IsQuoted()
    {
        Assert.Equal(
            @"""C:\Program Files\dotnet\dotnet.exe"" host",
            WindowsHostStart.CommandLine(@"C:\Program Files\dotnet\dotnet.exe", ["host"]));
    }

    // Each row: the argument and its spelling on the command line after the program. An empty argument is a pair of
    // quotes; white space is quoted; 2n backslashes before a quote are read as n backslashes, so the backslashes
    // before a quote of the argument and before the closing quote are doubled; 2n+1 backslashes before a quote are
    // read as n backslashes and a literal quote; backslashes before any other character are taken as they are.
    [Theory]
    [InlineData("", @"""""")]
    [InlineData("a b", @"""a b""")]
    [InlineData("a\tb", "\"a\tb\"")]
    [InlineData(@"say ""hi""", @"""say \""hi\""""")]
    [InlineData(@"C:\dir\", @"C:\dir\")]
    [InlineData(@"C:\dir\\", @"C:\dir\\")]
    [InlineData(@"C:\my dir\", @"""C:\my dir\\""")]
    [InlineData(@"a b\\", @"""a b\\\\""")]
    [InlineData(@"a\""b c", @"""a\\\""b c""")]
    [InlineData(@"a\\""b c", @"""a\\\\\""b c""")]
    [InlineData(@"C:\Program Files\x", @"""C:\Program Files\x""")]
    [InlineData(@"\\server\share\my dir\file.txt", @"""\\server\share\my dir\file.txt""")]
    [InlineData(@"\\server\share\file.txt", @"\\server\share\file.txt")]
    public void CommandLine_OneArgument_IsSpelledByTheSplitRules(string argument, string spelled) =>
        Assert.Equal("\"" + Program + "\" " + spelled, WindowsHostStart.CommandLine(Program, [argument]));

    // The property that matters: the split of the command line gives the program and every argument back as they were.
    [Theory]
    [MemberData(nameof(NastyRows))]
    public void CommandLine_SplitAgain_GivesTheArgumentsBack(int row) =>
        AssertSplitsBack(Program, _nasty[row]);

    [Theory]
    [MemberData(nameof(NastyRows))]
    public void CommandLine_ProgramWithSpacesSplitAgain_GivesTheProgramAndTheArgumentsBack(int row) =>
        AssertSplitsBack(@"C:\Program Files\dotnet\dotnet.exe", _nasty[row]);

    // The first word is read up to the next quote, so no spelling carries a quote in the program.
    [Theory]
    [InlineData(@"C:\a""b\uicheck.exe")]
    [InlineData("\"")]
    [InlineData(@"""C:\uicheck\uicheck.exe""")]
    public void CommandLine_ProgramWithAQuote_IsNull(string program) =>
        Assert.Null(WindowsHostStart.CommandLine(program, ["host"]));

    [Fact]
    public void CommandLine_NullProgram_Throws() =>
        Assert.Throws<ArgumentNullException>(() => WindowsHostStart.CommandLine(null!, []));

    [Fact]
    public void CommandLine_NullArguments_Throws() =>
        Assert.Throws<ArgumentNullException>(() => WindowsHostStart.CommandLine(Program, null!));

    // A program with a quote has no command line, so the start gives null before any call of the system.
    [Fact]
    public void Start_ProgramWithAQuote_ReturnsNull()
    {
        using SafeProcessHandle? started = WindowsHostStart.Start(@"C:\a""b\uicheck.exe", ["host"]);

        Assert.Null(started);
    }

    [Fact]
    [SupportedOSPlatform("windows")]
    public void Start_ProgramThatDoesNotExist_ReturnsNull()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "CreateProcessW of Windows");
        string missing = Path.Combine(Path.GetTempPath(), "uicheck-no-such-program-" + Guid.NewGuid().ToString("N") + ".exe");

        using SafeProcessHandle? started = WindowsHostStart.Start(missing, ["host"]);

        Assert.Null(started);
    }

    // The test process holds the write end of a pipe as an inheritable handle while it starts a child that lives about
    // ten seconds (ping waits a second between its eleven echoes). Once the local copy of the write end is closed, a
    // read of the pipe reaches its end at once while the child still runs: the child holds no copy. A child that had
    // inherited the handle would keep the read waiting until it ended, past the bound of the read. The child ends by
    // itself; the test waits for that end.
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task Start_WithAnInheritableHandleInTheTestProcess_TheChildDoesNotHoldItAsync()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "CreateProcessW of Windows");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        await using AnonymousPipeServerStream server = new(PipeDirection.In, HandleInheritability.Inheritable);
        string shell = Path.Combine(Environment.SystemDirectory, "cmd.exe");

        using SafeProcessHandle? child = WindowsHostStart.Start(shell, ["/c", "ping", "-n", "11", "127.0.0.1"]);

        Assert.NotNull(child);
        using ProcessExit exit = new(child);
        try
        {
            server.DisposeLocalCopyOfClientHandle();
            byte[] buffer = new byte[1];
            int read = await server.ReadAsync(buffer, cancellationToken).AsTask()
                .WaitAsync(TimeSpan.FromSeconds(3), TimeProvider.System, cancellationToken);

            Assert.Equal(0, read);
            Assert.False(exit.WaitOne(TimeSpan.Zero), "the child ended before the read, so the read proves nothing");
        }
        finally
        {
            _ = exit.WaitOne(TimeSpan.FromSeconds(30));
        }
    }

    // The command line of the program with the arguments, split again by the reference splitter.
    private static void AssertSplitsBack(string program, string[] arguments)
    {
        string? line = WindowsHostStart.CommandLine(program, arguments);

        Assert.NotNull(line);
        (string splitProgram, List<string> splitArguments) = ArgvSplitter.Split(line);
        Assert.Equal(program, splitProgram);
        Assert.Equal(arguments, splitArguments, StringComparer.Ordinal);
    }

    // The split of a command line by the documented rules of the C runtime and CommandLineToArgvW. The first word, the
    // program, is read up to the next quote when it starts with one, otherwise up to white space. After it, spaces and
    // tabs outside quotes end an argument; 2n backslashes before a quote give n backslashes and the quote opens or
    // closes a quoted part; 2n+1 backslashes before a quote give n backslashes and a literal quote; backslashes before
    // any other character stay as they are; any other quote opens or closes a quoted part.
    private sealed class ArgvSplitter(string line)
    {
        private int _index;

        private bool AtBlank => _index < line.Length && line[_index] is ' ' or '\t';

        public static (string Program, List<string> Arguments) Split(string line)
        {
            ArgvSplitter splitter = new(line);
            string program = splitter.ReadProgram();
            List<string> arguments = [];
            while (splitter.ReadArgument() is string argument)
            {
                arguments.Add(argument);
            }

            return (program, arguments);
        }

        private string ReadProgram()
        {
            if (line.StartsWith('"'))
            {
                int end = line.IndexOf('"', 1);
                end = end < 0 ? line.Length : end;
                _index = Math.Min(end + 1, line.Length);
                return line[1..end];
            }

            while (_index < line.Length && !AtBlank)
            {
                _index++;
            }

            return line[.._index];
        }

        // The next argument, or null at the end of the line.
        private string? ReadArgument()
        {
            while (AtBlank)
            {
                _index++;
            }

            if (_index == line.Length)
            {
                return null;
            }

            StringBuilder argument = new();
            bool quoted = false;
            while (_index < line.Length && (quoted || !AtBlank))
            {
                char character = line[_index];
                if (character is '\\')
                {
                    quoted = ReadBackslashes(argument, quoted);
                    continue;
                }

                if (character is '"')
                {
                    quoted = !quoted;
                }
                else
                {
                    _ = argument.Append(character);
                }

                _index++;
            }

            return argument.ToString();
        }

        // A run of backslashes and the quote after it, if any; whether the argument is inside quotes after it.
        private bool ReadBackslashes(StringBuilder argument, bool quoted)
        {
            int start = _index;
            while (_index < line.Length && line[_index] is '\\')
            {
                _index++;
            }

            int backslashes = _index - start;
            if (_index == line.Length || line[_index] is not '"')
            {
                _ = argument.Append('\\', backslashes);
                return quoted;
            }

            _index++;
            _ = argument.Append('\\', backslashes / 2);
            if (backslashes % 2 is 1)
            {
                _ = argument.Append('"');
                return quoted;
            }

            return !quoted;
        }
    }

    // The end of a started process as a wait handle; the handle stays owned by the SafeProcessHandle.
    private sealed class ProcessExit : WaitHandle
    {
        public ProcessExit(SafeProcessHandle process) =>
            SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
    }
}
