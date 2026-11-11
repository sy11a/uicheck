using System.CommandLine;
using Uicheck.Acuui;
using Uicheck.Core;

[assembly: CLSCompliant(true)]

namespace Uicheck.Cli;

// The entry point of the console.
internal static class Program
{
    // The layers compiled into the executable; the site profile picks one (decision 0002 B3).
    internal static readonly ISiteLayer[] Layers = [new AcuuiLayer()];

    private static int Main(string[] args) => Run(args);

    // The body of the entry point; a test calls it without starting the process.
    internal static int Run(string[] args)
    {
        RootCommand rootCommand = new("Question-shaped UI checks for an agent");
        ParseResult parseResult = rootCommand.Parse(args);
        return parseResult.Invoke();
    }
}
