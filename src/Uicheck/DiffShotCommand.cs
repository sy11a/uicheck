using System.CommandLine;
using System.Globalization;
using Uicheck.Core.Output;
using Uicheck.Core.Shots;

namespace Uicheck.Cli;

// The diff-shot command: two pictures of the shot command, compared pixel by pixel. The
// command runs in the client itself: no host, no browser, no site.
internal static class DiffShotCommand
{
    // The line of a tolerance that is not a number of 0-255.
    internal const string BadTolerance = "bad tolerance: use 0-255";

    // The line of a failure the command did not foresee: it never holds the reason.
    internal const string Failed = "diff-shot failed";

    // Adds the diff-shot command to the root command.
    internal static void Add(RootCommand rootCommand)
    {
        Argument<string> a = new("a") { Description = "The first picture, a PNG file." };
        Argument<string> b = new("b") { Description = "The second picture, a PNG file." };
        Option<string> tolerance = new("--tolerance")
        {
            Description = "The largest difference of one channel that still counts as the same, 0-255.",
            DefaultValueFactory = _ => "0",
        };
        Program.NeedsItsValue(tolerance, "--tolerance needs a tolerance of 0-255");

        Command command = new("diff-shot") { Description = "Compares two pictures of the shot command pixel by pixel." };
        command.Add(a);
        command.Add(b);
        command.Add(tolerance);
        command.SetAction(result => Run(result, a, b, tolerance));
        rootCommand.Add(command);
    }

    // The diff-shot command: the last resort catches every failure, so that no word of an
    // exception ever reaches the console.
    private static int Run(ParseResult result, Argument<string> a, Argument<string> b, Option<string> tolerance)
    {
        Answer answer;
        try
        {
            answer = Diff(
                result.GetValue(a) ?? string.Empty,
                result.GetValue(b) ?? string.Empty,
                result.GetValue(tolerance));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The last resort: the reason of the failure never reaches the console.
            answer = new Answer(Failed, ExitCode.Unavailable);
        }

        Console.Out.WriteLine(answer.Line);
        return (int)answer.Code;
    }

    // The body of the command: the tolerance, then the comparison of the core.
    internal static Answer Diff(string a, string b, string? tolerance)
    {
        if (!int.TryParse(tolerance, NumberStyles.None, CultureInfo.InvariantCulture, out int value) ||
            value > ShotDiff.MaxTolerance)
        {
            return new Answer(BadTolerance, ExitCode.Usage);
        }

        ShotDiffResult diff = ShotDiff.Compare(a, b, value);
        return new Answer(ShotDiff.Format(diff), diff.Code);
    }
}
