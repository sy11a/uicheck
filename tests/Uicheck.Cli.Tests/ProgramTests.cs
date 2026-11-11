using Uicheck.Core;
using Xunit;

[assembly: CLSCompliant(false)]

namespace Uicheck.Cli.Tests;

public sealed class ProgramTests
{
    [Fact]
    public void Run_Version_ReturnsZero()
    {
        (int exitCode, string _, string _) = RunCaptured("--version");

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void Run_UnknownOption_ReturnsNonZero()
    {
        (int exitCode, string _, string _) = RunCaptured("--no-such-option");

        Assert.NotEqual(0, exitCode);
    }

    [Fact]
    public void Layers_HoldExactlyOneSiteLayer_NamedAcuui()
    {
        ISiteLayer layer = Assert.Single(Program.Layers);

        Assert.Equal("acuui", layer.Name);
    }

    // Runs the entry point with the console redirected, and restores it afterwards.
    private static (int ExitCode, string Out, string Error) RunCaptured(string argument)
    {
        TextWriter originalOut = Console.Out;
        TextWriter originalError = Console.Error;
        using StringWriter capturedOut = new();
        using StringWriter capturedError = new();
        try
        {
            Console.SetOut(capturedOut);
            Console.SetError(capturedError);
            int exitCode = Program.Run([argument]);
            return (exitCode, capturedOut.ToString(), capturedError.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }
}
