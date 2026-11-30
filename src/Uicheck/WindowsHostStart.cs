using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Uicheck.Cli;

// The start of the host on Windows: CreateProcessW with no handle inherited at all. A start
// through Process with redirected streams passes every inheritable handle of the client to
// the host, not only the three redirected ones: a handle the client itself inherited from its
// caller, to the write end of the output the caller reads, among them. The host would hold
// that write end for its whole life, and the caller would wait for the host to end. With no
// handle inherited the host gets the console of its own that CREATE_NO_WINDOW gives it, and
// nothing of the client. The command line is plain text and is built the same on every
// system.
internal static class WindowsHostStart
{
    // CREATE_NO_WINDOW: the host is a console program and runs without a window, as the start
    // through Process with CreateNoWindow did.
    private const uint CreateNoWindow = 0x08000000;

    // Starts the program with the arguments, inheriting no handle, the environment and the
    // working directory of this process; the handle of the process that started, or null when
    // it did not start. The handle of its first thread is closed at once. Only Windows
    // calls it.
    internal static SafeProcessHandle? Start(string program, IReadOnlyList<string> arguments)
    {
        string? line = CommandLine(program, arguments);
        if (line is null)
        {
            return null;
        }

        // CreateProcessW may write into the command line: it gets a copy of its own, with
        // the closing null character.
        char[] buffer = new char[line.Length + 1];
        line.CopyTo(0, buffer, 0, line.Length);
        StartupInfo startup = new() { Size = (uint)Marshal.SizeOf<StartupInfo>() };
        try
        {
            if (!Program.NativeMethods.CreateProcess(
                program,
                buffer,
                processAttributes: 0,
                threadAttributes: 0,
                inheritHandles: false,
                CreateNoWindow,
                environment: 0,
                currentDirectory: null,
                ref startup,
                out ProcessInformation started))
            {
                // The program of this process cannot be started again.
                return null;
            }

            _ = Program.NativeMethods.CloseHandle(started.Thread);
            return new SafeProcessHandle(started.Process, ownsHandle: true);
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            // The call is not there: the host did not start.
            return null;
        }
    }

    // The command line of the program with the arguments, quoted the way the C runtime and
    // CommandLineToArgvW split it again: the program first, in quotes, without escapes (the
    // first word is read up to the next quote); then each argument, bare when it has no white
    // space and no quote, otherwise in quotes, a quote inside escaped by a backslash and the
    // backslashes before a quote or before the closing quote doubled. Null when the program
    // holds a quote: no first word can carry it, and no file name on Windows has one.
    internal static string? CommandLine(string program, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);

        if (program.Contains('"', StringComparison.Ordinal))
        {
            return null;
        }

        StringBuilder line = new();
        _ = line.Append('"').Append(program).Append('"');
        foreach (string argument in arguments)
        {
            _ = line.Append(' ');
            AppendArgument(line, argument);
        }

        return line.ToString();
    }

    // One argument on the command line, quoted when it has to be.
    private static void AppendArgument(StringBuilder line, string argument)
    {
        if (argument.Length > 0 && !NeedsQuotes(argument))
        {
            _ = line.Append(argument);
            return;
        }

        _ = line.Append('"');
        int index = 0;
        while (index < argument.Length)
        {
            int backslashes = 0;
            while (index < argument.Length && argument[index] == '\\')
            {
                backslashes++;
                index++;
            }

            if (index == argument.Length)
            {
                // The backslashes before the closing quote are doubled: they stay
                // backslashes, and the quote closes the argument.
                _ = line.Append('\\', backslashes * 2);
            }
            else if (argument[index] == '"')
            {
                // The backslashes before a quote are doubled, and the quote is escaped.
                _ = line.Append('\\', (backslashes * 2) + 1).Append('"');
                index++;
            }
            else
            {
                // Backslashes before any other character are taken as they are.
                _ = line.Append('\\', backslashes).Append(argument[index]);
                index++;
            }
        }

        _ = line.Append('"');
    }

    // Tells whether the argument has white space or a quote, which the split would take for
    // the end of the argument or for a quote of its own.
    private static bool NeedsQuotes(string argument)
    {
        foreach (char character in argument)
        {
            if (char.IsWhiteSpace(character) || character == '"')
            {
                return true;
            }
        }

        return false;
    }

    // STARTUPINFOW: only its size is set. No standard handle is passed: the host has the
    // handles of the console of its own, or none, and never one of the client.
    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupInfo
    {
        public uint Size;
        public nint Reserved;
        public nint Desktop;
        public nint Title;
        public uint X;
        public uint Y;
        public uint XSize;
        public uint YSize;
        public uint XCountChars;
        public uint YCountChars;
        public uint FillAttribute;
        public uint Flags;
        public ushort ShowWindow;
        public ushort Reserved2Size;
        public nint Reserved2;
        public nint StandardInput;
        public nint StandardOutput;
        public nint StandardError;
    }

    // PROCESS_INFORMATION: the handles of the process and of its first thread, and their
    // numbers.
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProcessInformation
    {
        public nint Process;
        public nint Thread;
        public uint ProcessId;
        public uint ThreadId;
    }
}
