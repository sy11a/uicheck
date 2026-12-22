using System.CommandLine;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;

namespace Uicheck.Cli;

// The install-browsers command: the Playwright driver beside the executable installs Chromium.
// The command runs in the client itself: it does not use the host. It is a command of the
// operator: a mirror PLAYWRIGHT_*DOWNLOAD_HOST (plain or npm_config_/npm_package_config_),
// PLAYWRIGHT_DRIVER_SEARCH_PATH, PLAYWRIGHT_NODEJS_PATH, or a variable of node or OpenSSL that
// loads code or weakens the https (BrowserInstall.IsRefusedVariable) in the environment
// refuses it (exit 2). The driver gets only the variables of the allow-list
// (BrowserInstall.IsDriverVariable), and PLAYWRIGHT_DOWNLOAD_HOST only from --download-host
// https://<host>. The driver prints its progress on stderr (its stdout is our stderr while it
// runs), so the answer is the one line on stdout. PLAYWRIGHT_BROWSERS_PATH is kept: it is where
// the browsers go, and it must be a full path (exit 2 otherwise); its npm forms and INIT_CWD,
// which the host's driver would read at run time, refuse the install, so both use one folder.
internal static class InstallBrowsersCommand
{
    // The standard handles of Windows.
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;

    // The descriptors of stdout and stderr on Linux, and the command of fcntl that copies a
    // descriptor that closes on exec (no child inherits the copy).
    private const int StdoutDescriptor = 1;
    private const int StderrDescriptor = 2;
    private const int DuplicateCloseOnExec = 1030;

    // Adds the install-browsers command to the root command.
    internal static void Add(RootCommand rootCommand)
    {
        Option<string> downloadHost = new("--download-host")
        {
            Description = "The https mirror the driver downloads Chromium from; PLAYWRIGHT_DOWNLOAD_HOST in the environment refuses the install.",
        };
        Program.NeedsItsValue(downloadHost, "--download-host needs a host");
        Command command = new("install-browsers")
        {
            Description = "Installs Chromium for the tool through the Playwright driver that ships with it (for the operator). " +
                "The browsers go where PLAYWRIGHT_BROWSERS_PATH (a full path) or the platform's default cache says, " +
                "the same place uicheck looks at run time.",
        };
        command.Add(downloadHost);
        command.SetAction(result =>
        {
            string? host = result.GetValue(downloadHost);
            Answer answer = BrowserInstall.RunInEnvironment(
                VariableNames(),
                Environment.GetEnvironmentVariable(BrowserInstall.BrowsersPathVariable),
                host,
                arguments => RunDriver(host, arguments));
            Console.Out.WriteLine(answer.Line);
            return (int)answer.Code;
        });
        rootCommand.Add(command);
    }

    // The names of the variables of the environment of this process.
    private static string[] VariableNames() =>
        [.. Environment.GetEnvironmentVariables().Keys.OfType<string>()];

    // Runs the driver with the variables of the allow-list and the mirror of the command line
    // alone, its output on stderr.
    private static int RunDriver(string? host, string[] arguments)
    {
        // The driver is a child process: it inherits the environment of this process, the last
        // thing this process does. Every variable off the allow-list of BrowserInstall goes, so
        // no variable of node, OpenSSL, npm or Playwright reaches the driver but those of the
        // list: the mirror is the one of --download-host, or none.
        foreach (string name in VariableNames())
        {
            if (!BrowserInstall.IsDriverVariable(name))
            {
                Environment.SetEnvironmentVariable(name, value: null);
            }
        }

        Environment.SetEnvironmentVariable(BrowserInstall.DownloadHostVariable, host);
        return OnStandardError(() => BrowserInstall.PlaywrightDriver(arguments));
    }

    // Runs the action with stdout pointed at stderr: the writer of the console and the
    // standard output that a child inherits. The console keeps its own copy of stdout, made
    // by the flush before the swap, and stdout is put back after the action. When the swap
    // cannot be made, the action runs all the same (the progress then reaches stdout).
    private static int OnStandardError(Func<int> action)
    {
        Console.Out.Flush();
        TextWriter output = Console.Out;
        Console.SetOut(Console.Error);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return OnStandardErrorWindows(action);
            }

            return OperatingSystem.IsLinux() ? OnStandardErrorLinux(action) : action();
        }
        finally
        {
            Console.SetOut(output);
        }
    }

    // The swap on Windows: the standard output handle of the process, which a child that
    // does not redirect its streams inherits.
    private static int OnStandardErrorWindows(Func<int> action)
    {
        nint output;
        try
        {
            output = Program.NativeMethods.GetStdHandle(StdOutputHandle);
            nint error = Program.NativeMethods.GetStdHandle(StdErrorHandle);
            if (error is 0 or -1 || !Program.NativeMethods.SetStdHandle(StdOutputHandle, error))
            {
                return action();
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return action();
        }

        try
        {
            return action();
        }
        finally
        {
            _ = Program.NativeMethods.SetStdHandle(StdOutputHandle, output);
        }
    }

    // The swap on Linux: descriptor 1 becomes a copy of descriptor 2, and the saved copy of
    // descriptor 1 (closed on exec) puts it back.
    private static int OnStandardErrorLinux(Func<int> action)
    {
        int saved;
        try
        {
            saved = Program.NativeMethods.Fcntl(StdoutDescriptor, DuplicateCloseOnExec, StderrDescriptor + 1);
            if (saved < 0)
            {
                return action();
            }

            if (Program.NativeMethods.Dup2(StderrDescriptor, StdoutDescriptor) < 0)
            {
                _ = Program.NativeMethods.Close(saved);
                return action();
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return action();
        }

        try
        {
            return action();
        }
        finally
        {
            _ = Program.NativeMethods.Dup2(saved, StdoutDescriptor);
            _ = Program.NativeMethods.Close(saved);
        }
    }
}
