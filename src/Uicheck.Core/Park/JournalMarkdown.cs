using System.Globalization;
using System.Text;
using Uicheck.Core.Output;

namespace Uicheck.Core.Park;

/// <summary>
/// The Markdown record of an export: one numbered step per line of the span of the
/// journal, the command as it was typed, a sentence for the kind of the command, and the
/// answer as the journal holds it. A picture a shot of the span names links under
/// <c>shots/</c> beside the record. The plan of the export, when one was asked for, is
/// named at the end: its file, the steps that write, and the lines the plan dropped.
/// </summary>
public static class JournalMarkdown
{
    // The number of characters a path of the record may show.
    private const int MaxShownPath = 4096;

    /// <summary>
    /// Renders the record of a span of a journal.
    /// </summary>
    /// <param name="session">The name of the session.</param>
    /// <param name="site">The name of the site.</param>
    /// <param name="steps">The steps of the span, in the order of the journal.</param>
    /// <param name="plan">The plan of the export; null when none was asked for.</param>
    /// <param name="planPath">The path of the plan file; null when no plan was asked for.</param>
    /// <returns>The record.</returns>
    public static string Render(
        string session,
        string site,
        IReadOnlyList<ParkStep> steps,
        JournalPlanResult? plan,
        string? planPath)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(steps);

        StringBuilder builder = new();
        builder.Append("# Reproduce steps of session ").Append(session).Append("\n\n");
        builder.Append("Site: ").Append(site).Append("\n\n");

        int number = 0;
        foreach (ParkStep step in steps)
        {
            number++;
            builder.Append(number.ToString(CultureInfo.InvariantCulture)).Append(". ").Append(Typed(step)).Append('\n');
            builder.Append("   ").Append(Sentence(step.Command)).Append('\n');
            builder.Append("   Answer: ").Append(step.Answer).Append('\n');
            if (ParkBaseline.PicturePath(step.Answer) is { } picture)
            {
                string name = Path.GetFileName(picture);
                builder.Append("   Picture: [shots/").Append(name).Append("](shots/").Append(name).Append(")\n");
            }

            builder.Append('\n');
        }

        if (plan is null)
        {
            return builder.ToString();
        }

        builder.Append("## Plan\n\n");
        if (plan.Steps.Count is 0)
        {
            builder.Append("No plan: the span holds no step the plan takes.\n");
        }
        else
        {
            builder.Append("Plan file: ").Append(PageText.LocalPath(planPath, MaxShownPath)).Append('\n');
        }

        if (plan.Writes > 0)
        {
            builder.Append("The plan holds ")
                .Append(plan.Writes.ToString(CultureInfo.InvariantCulture))
                .Append(" steps that write (set, act, press, a new or closed tab): running the plan changes the stand.\n");
        }

        Dropped(builder, plan.EnvDropped, "env line", "env lines");
        Dropped(builder, plan.RefusedDropped, "refused line", "refused lines");
        Dropped(builder, plan.CapDropped, "line over the plan caps", "lines over the plan caps");
        return builder.ToString();
    }

    // The command as the agent typed it: the name of the command and the words it got, as
    // the journal holds them.
    private static string Typed(ParkStep step) =>
        step.Args.Count is 0 ? step.Command : step.Command + " " + string.Join(' ', step.Args);

    // One dropped line of the plan, named when there was one.
    private static void Dropped(StringBuilder builder, int count, string singular, string plural)
    {
        if (count <= 0)
        {
            return;
        }

        builder.Append("dropped ")
            .Append(count.ToString(CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(count is 1 ? singular : plural)
            .Append('\n');
    }

    // The sentence of the kind of a command, one per command: the words the help of the
    // command line shows. A command the table does not name ran all the same, and the
    // line above it holds the way it was typed.
    private static string Sentence(string command)
    {
        return command switch
        {
            "open" => "Opens a page of the site.",
            "get" => "Reads the value of an element of the page.",
            "set" => "Writes the value of an element of the page.",
            "act" => "Acts on an element of the page.",
            "press" => "Presses a key or a chord on an element of the page, or on the focused one.",
            "hover" => "Moves the mouse over an element of the page and reads its tooltip.",
            "tab" => "Switches to a tab, opens a target in a new tab, or closes a tab.",
            "tabs" => "Lists the tabs of the session and names the current one.",
            "frame" => "Makes a frame of the page the current one.",
            "frames" => "Lists the frames of the page of the current tab.",
            "dialog" => "Arms the answer of the next native dialog.",
            "mark" => "Marks the session and takes its tables away.",
            "find" => "Finds the elements of the page.",
            "menu" => "Walks a menu of the page by a path.",
            "tree" => "Shows the tree of a region of the page.",
            "net" => "Shows the requests of the page since the mark.",
            "errors" => "Shows the errors of the page since the mark.",
            "cache" => "Tells whether the build of the page is stale.",
            "shot" => "Takes the picture of an element of the page.",
            "map" => "Maps the views and fields of a screen of the site.",
            "top" => "Sets the current tab of the session at the main frame of its page.",
            _ => "Ran a command of the site.",
        };
    }
}
