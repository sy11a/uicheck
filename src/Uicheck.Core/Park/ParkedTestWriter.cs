using System.Globalization;
using System.Text;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Park;

/// <summary>
/// The writer of a parked test: the selected steps of a journal become
/// one helper call each. A pure function: no IO. The text of a journal reaches the source
/// only as regular literals; the names come from the command line, and the comments hold the
/// number of the step and a command name of the fixed list.
/// </summary>
public static class ParkedTestWriter
{
    /// <summary>
    /// The line when no step of the range has a call.
    /// </summary>
    public const string NothingToPark = "nothing to park";

    // The indent of a call in the method of the test.
    private const string CallIndent = "        ";

    // The longest version the header shows.
    private const int MaxVersion = 64;

    /// <summary>
    /// Writes the source of a parked test.
    /// </summary>
    /// <param name="request">What the test is written from.</param>
    /// <returns>The source and its counts, or the line that refuses the test.</returns>
    public static ParkResult Write(ParkRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? refusal = Refusal(request);
        if (refusal is not null)
        {
            return ParkResult.Failed(refusal);
        }

        StringBuilder body = new();
        int replayed = 0;
        int asserts = 0;
        int skipped = 0;
        for (int index = 0; index < request.Steps.Count; index++)
        {
            ParkStep step = request.Steps[index];
            StepCall call = CallOf(index, request);
            if (call.Error is not null)
            {
                return ParkResult.Failed(call.Error);
            }

            if (call.Call is null)
            {
                skipped++;
                continue;
            }

            replayed++;
            asserts += call.IsAssert ? 1 : 0;
            body.Append(CallIndent).Append("await ").Append(call.Call).Append("; // step ")
                .Append(CSharpLiteral.Of(step.Number)).Append(' ').Append(call.Command).Append('\n');
        }

        return replayed is 0
            ? ParkResult.Failed(NothingToPark)
            : ParkResult.Written(Source(request, body.ToString()), replayed, asserts, skipped);
    }

    // The line that refuses the test before any step is mapped: the name, the site, a net
    // step that needs the steps before the range, a step that failed in the journal, a
    // marked step of the wrong command.
    private static string? Refusal(ParkRequest request)
    {
        if (!ParkName.IsValid(request.Name))
        {
            return ParkName.BadName;
        }

        if (!SiteName.IsValid(request.Site))
        {
            return "bad site name";
        }

        if (NetCall.RangeRefusal(request.Journal, request.Steps) is { } needsSteps)
        {
            return needsSteps;
        }

        ParkStep? failed = request.Steps.FirstOrDefault(step => step.Code is not 0);
        if (failed is not null)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"step {failed.Number} failed in the journal: exit {failed.Code}");
        }

        return MarkRefusal(request, request.TreeAsserts, BaselineCall.Tree)
            ?? MarkRefusal(request, request.ShotAsserts, BaselineCall.Shot);
    }

    // The line of a marked step that is not a step of the command in the range.
    private static string? MarkRefusal(ParkRequest request, IReadOnlyList<int> numbers, string command)
    {
        foreach (int number in numbers)
        {
            bool found = request.Steps.Any(step =>
                step.Number == number && string.Equals(step.Command, command, StringComparison.Ordinal));
            if (!found)
            {
                return string.Create(CultureInfo.InvariantCulture, $"step {number} is not a {command}");
            }
        }

        return null;
    }

    // The call of the step at that index: the name of the command is matched against the
    // fixed list and never echoed.
    private static StepCall CallOf(int index, ParkRequest request)
    {
        ParkStep step = request.Steps[index];
        return step.Command switch
        {
            "open" => ReplayCall.Of(step, "open", "OpenAsync", needed: 1, addressed: false),
            "set" => ReplayCall.Of(step, "set", "SetAsync", needed: 2, addressed: true),
            "act" => ReplayCall.Of(step, "act", "ActAsync", needed: 1, addressed: true),
            "press" => ReplayCall.OfPress(step),
            "tab" => ReplayCall.OfTab(step),
            "frame" => ReplayCall.OfFrame(step),
            GetCall.Command => GetCall.Of(step),
            NetCall.Command => NetCall.Of(step),
            CacheCall.Command when MarkCall.IsReset(step) => MarkCall.Of(request.Steps, index),
            CacheCall.Command => CacheCall.Of(step),
            MarkCall.Command => MarkCall.Of(request.Steps, index),
            BaselineCall.Tree when request.TreeAsserts.Contains(step.Number) => BaselineCall.TreeOf(step),
            BaselineCall.Shot when request.ShotAsserts.Contains(step.Number) => BaselineCall.ShotOf(step),
            _ => StepCall.Skip,
        };
    }

    // The whole source around the calls.
    private static string Source(ParkRequest request, string calls)
    {
        string category = ParkName.IsCategory(request.Category) ? request.Category : request.Site;
        StringBuilder source = new();
        source.Append("// Parked by uicheck ").Append(Version(request.Version))
            .Append(". Review, then move to parked/ to accept.\n")
            .Append("// Values typed with set are replayed as recorded: check that none is a secret.\n")
            .Append("using NUnit.Framework;\n")
            .Append("using Uicheck.Testing;\n")
            .Append('\n')
            .Append("namespace Parked;\n")
            .Append('\n')
            .Append("[TestFixture]\n")
            .Append("[Category(").Append(CSharpLiteral.Of(category)).Append(")]\n")
            .Append("public sealed class ").Append(request.Name).Append(" : ParkedTest\n")
            .Append("{\n")
            .Append("    protected override string Site => ").Append(CSharpLiteral.Of(request.Site)).Append(";\n")
            .Append('\n')
            .Append("    [Test]\n")
            .Append("    public async Task ").Append(request.Name).Append("Async()\n")
            .Append("    {\n")
            .Append(calls)
            .Append("    }\n")
            .Append("}\n");
        return source.ToString();
    }

    // The version as the header comment shows it: ASCII letters, digits and the marks of
    // a version only, else "unknown".
    private static string Version(string version)
    {
        bool plain = version.Length is > 0 and <= MaxVersion && version.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '+');
        return plain ? version : "unknown";
    }
}
