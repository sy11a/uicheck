using System.CommandLine;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;

namespace Uicheck.Cli;

// The install-browsers command: the Playwright driver beside the executable installs Chromium.
// The command runs in the client itself: it does not use the host. The driver prints its own
// progress; our answer is the last line on stdout.
internal static class InstallBrowsersCommand
{
    // Adds the install-browsers command to the root command.
    internal static void Add(RootCommand rootCommand)
    {
        Command command = new("install-browsers")
        {
            Description = "Installs Chromium for the tool through the Playwright driver that ships with it.",
        };
        command.SetAction(_ =>
        {
            Answer answer = BrowserInstall.Run();
            Console.Out.WriteLine(answer.Line);
            return (int)answer.Code;
        });
        rootCommand.Add(command);
    }
}
