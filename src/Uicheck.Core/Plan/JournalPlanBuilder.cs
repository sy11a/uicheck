using System.Globalization;
using System.Text.Json;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

/// <summary>
/// The builder of the plan of an export: one step per line of the span the contract of the
/// plan takes, with the line of the journal it came from. A line the contract refuses is
/// dropped: an exit of the environment (3 or 4), a command off the allow-list, words the
/// command does not take, words the reader of a plan refuses (a key that is no key, a
/// frame, a tab, a dialog that is no accept or dismiss, a net that reads every tab, a net
/// path that reads like a secret, a target that is no target of the plan), or a field over
/// its cap. The steps stay under the caps of a plan file: a step more than the most steps,
/// and a file over its bytes, drop the steps at the end.
/// </summary>
public static class JournalPlanBuilder
{
    // The words a command of the plan takes: the least and the most of them. A command the
    // table does not name is a command the plan does not take.
    private static readonly Dictionary<string, (int Least, int Most)> _words = new(StringComparer.Ordinal)
    {
        ["open"] = (1, 1),
        ["get"] = (1, 1),
        ["set"] = (2, 2),
        ["act"] = (1, 1),
        ["press"] = (1, 2),
        ["hover"] = (1, 1),
        ["tab"] = (1, 2),
        ["frame"] = (1, 1),
        ["dialog"] = (1, 1),
        ["mark"] = (0, 0),
        ["net"] = (1, 2),
        ["errors"] = (0, 0),
        ["find"] = (1, 1),
        ["cache"] = (0, 0),
        ["shot"] = (1, 1),
    };

    /// <summary>
    /// Builds the plan of a span of a journal, as the export's builder asks for.
    /// </summary>
    /// <param name="site">The name of the site the plan runs on.</param>
    /// <param name="session">The name of the session the span came from.</param>
    /// <param name="steps">The steps of the span, in the order of the journal.</param>
    /// <returns>The plan, and the bytes of its file; null bytes when no step is left.</returns>
    public static (JournalPlanResult Result, byte[]? Bytes) Build(
        string site,
        string session,
        IReadOnlyList<ParkStep> steps)
    {
        ArgumentNullException.ThrowIfNull(site);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(steps);

        List<string> targets = [];
        List<JournalPlanStep> kept = [];
        int env = 0;
        int refused = 0;
        foreach (ParkStep step in steps)
        {
            if (step.Code is 3 or 4)
            {
                // The environment was not there for the line: the site was down, the host
                // was busy or a command timed out. A plan never replays it.
                env++;
                continue;
            }

            if (Draft(step, session, targets) is not { } draft)
            {
                refused++;
                continue;
            }

            kept.Add(draft);
        }

        int capped = 0;
        if (kept.Count > PlanContract.MaxSteps)
        {
            capped = kept.Count - PlanContract.MaxSteps;
            kept.RemoveRange(PlanContract.MaxSteps, capped);
        }

        byte[]? bytes = kept.Count is 0 ? null : Serialize(site, session, targets, kept, ref capped);
        return (new JournalPlanResult(kept, kept.Count(step => Writes(step)), env, refused, capped), bytes);
    }

    // The draft of one line of the journal; null when the contract of the plan refuses the
    // line: a command off the allow-list, words the command does not take, or a field over
    // its cap.
    private static JournalPlanStep? Draft(ParkStep step, string session, List<string> targets)
    {
        if (!_words.TryGetValue(step.Command, out (int Least, int Most) words)
            || step.Args.Count < words.Least || step.Args.Count > words.Most)
        {
            return null;
        }

        (string? Addr, string? Value, string? Glob, string? Path) fields = Fields(step.Command, step.Args);
        if (!Fits(step.Command, fields, targets) || !Plain(fields))
        {
            return null;
        }

        return new JournalPlanStep(
            "l" + step.Number.ToString(CultureInfo.InvariantCulture),
            step.Command,
            fields.Addr,
            fields.Value,
            fields.Glob,
            fields.Path,
            "journal " + session + ":" + step.Number.ToString(CultureInfo.InvariantCulture));
    }

    // The words of a line, mapped to the fields of the command: the address first, then the
    // value; a net takes the glob first and the path second. The count of the words is the
    // one the table of the words holds.
    private static (string? Addr, string? Value, string? Glob, string? Path) Fields(
        string command,
        IReadOnlyList<string> args)
    {
        return command switch
        {
            "net" => (null, null, args[0], args.Count is 2 ? args[1] : null),
            "set" => (args[0], args[1], null, null),
            "press" or "tab" => args.Count is 2 ? (args[1], args[0], null, null) : (null, args[0], null, null),
            "frame" or "find" or "dialog" => (null, args[0], null, null),
            "mark" or "errors" or "cache" => (null, null, null, null),
            _ => (args[0], null, null, null),
        };
    }

    // The words of a command, the way the reader of a plan reads them: a key that is a key,
    // a frame, a tab, a dialog that arms accept or dismiss, a net of the tab at hand, and a
    // target of the plan. Every other command the allow-list takes, its words alone decide.
    private static bool Fits(
        string command,
        (string? Addr, string? Value, string? Glob, string? Path) fields,
        List<string> targets)
    {
        return command switch
        {
            "open" => Target(fields.Addr!, targets),
            "press" => PressKey.IsValid(fields.Value),
            "tab" => Tab(fields, targets),
            "frame" => FrameWords.Fit([fields.Value!]),
            "dialog" => DialogWords.FitStep(fields.Value),
            "net" => Net(fields),
            _ => true,
        };
    }

    // A tab step: its words fit the command, and a tab that opens one names a target of the
    // plan.
    private static bool Tab(
        (string? Addr, string? Value, string? Glob, string? Path) fields,
        List<string> targets)
    {
        if (!TabWords.Fit(fields.Addr is null ? [fields.Value!] : [fields.Value!, fields.Addr]))
        {
            return false;
        }

        return fields.Value is not TabWords.New || Target(fields.Addr!, targets);
    }

    // A net step: its glob never reads every tab, and its path never reads like a secret.
    private static bool Net((string? Addr, string? Value, string? Glob, string? Path) fields)
    {
        return !string.Equals(fields.Glob, "--all-tabs", StringComparison.Ordinal)
            && (fields.Path is null || !PlanPlaceholders.IsSecretLike(fields.Path));
    }

    // Every field of a draft within the caps of the reader of a plan: not empty, within
    // its cap, and plain text that never breaks a line.
    private static bool Plain((string? Addr, string? Value, string? Glob, string? Path) fields)
    {
        return Within(fields.Addr, PlanContract.MaxFieldChars) && Within(fields.Value, PlanContract.MaxFieldChars)
            && Within(fields.Glob, PlanContract.MaxFieldChars) && Within(fields.Path, PlanContract.MaxPathChars);
    }

    // Tells whether the text of a field is one the reader of a plan takes.
    private static bool Within(string? text, int max) =>
        text is null || (text.Length > 0 && text.Length <= max && PlanJson.IsPlainText(text));

    // Tells whether the target of an open or of a new tab fits the plan: a target of the
    // plan or a site-relative path, never an absolute URL. The bare name of a target goes
    // into the targets of the plan, until the most of them is there.
    private static bool Target(string addr, List<string> targets)
    {
        if (addr.Contains("://", StringComparison.Ordinal) || addr.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        int cut = addr.IndexOfAny(['?', '#']);
        string head = cut < 0 ? addr : addr[..cut];
        if (head.StartsWith('/'))
        {
            return IsRelative(head);
        }

        if (head.Length is 0 || head.Length > PlanContract.MaxTargetChars || !PlanJson.IsPlainText(head)
            || !IsRelative(head) || head.Contains('?', StringComparison.Ordinal)
            || head.Contains('#', StringComparison.Ordinal) || head.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        if (targets.Contains(head, StringComparer.Ordinal))
        {
            return true;
        }

        if (targets.Count >= PlanContract.MaxTargets)
        {
            return false;
        }

        targets.Add(head);
        return true;
    }

    // Tells whether the text is a relative name or path: no scheme, no authority, no
    // backslash; the rule the compiler of a plan reads with.
    private static bool IsRelative(string text)
    {
        return !text.Contains(':', StringComparison.Ordinal)
            && !text.StartsWith("//", StringComparison.Ordinal)
            && !text.Contains('\\', StringComparison.Ordinal);
    }

    // Tells whether a step writes: a set, an act or a press, or a tab that opens or closes
    // one. The replay of the plan changes the stand for every one of them.
    private static bool Writes(JournalPlanStep step)
    {
        return step.Command is "set" or "act" or "press"
            || (step.Command is "tab" && (step.Value is TabWords.New or TabWords.Close));
    }

    // The bytes of the plan file: the head, the targets of its opens, and one step per line
    // it keeps. A file over the cap of a plan drops its steps at the end, one kept at
    // least, and the count of the dropped ones grows by it.
    private static byte[] Serialize(
        string site,
        string session,
        List<string> targets,
        List<JournalPlanStep> kept,
        ref int capped)
    {
        int count = kept.Count;
        byte[] bytes = Plan(site, session, targets, kept, count);
        while (bytes.Length > PlanContract.MaxPlanBytes && count > 1)
        {
            count--;
            capped++;
            bytes = Plan(site, session, targets, kept, count);
        }

        return bytes;
    }

    // The JSON of the plan with the first steps of the ones it keeps.
    private static byte[] Plan(
        string site,
        string session,
        List<string> targets,
        List<JournalPlanStep> kept,
        int count)
    {
        using MemoryStream memory = new();
        using (Utf8JsonWriter json = new(memory))
        {
            json.WriteStartObject();
            json.WriteString("contract", PlanContract.PlanContractName);
            json.WriteString("id", Id(session));
            json.WriteString("site", site);
            Targets(json, targets);
            json.WriteStartObject("limits");
            json.WriteNumber("steps", count);
            json.WriteEndObject();
            json.WriteStartArray("steps");
            for (int index = 0; index < count; index++)
            {
                Step(json, kept[index]);
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return memory.ToArray();
    }

    // The targets of the plan, when its opens and new tabs name any.
    private static void Targets(Utf8JsonWriter json, List<string> targets)
    {
        if (targets.Count is 0)
        {
            return;
        }

        json.WriteStartArray("targets");
        foreach (string target in targets)
        {
            json.WriteStringValue(target);
        }

        json.WriteEndArray();
    }

    // One step of the plan.
    private static void Step(Utf8JsonWriter json, JournalPlanStep step)
    {
        json.WriteStartObject();
        json.WriteString("id", step.Id);
        json.WriteString("cmd", step.Command);
        Optional(json, "addr", step.Addr);
        Optional(json, "value", step.Value);
        Optional(json, "glob", step.Glob);
        Optional(json, "path", step.Path);
        json.WriteString("src", step.Src);
        json.WriteEndObject();
    }

    // A field of a step: absent when the command takes none. The reader of a plan takes a
    // field exactly present-or-absent; a JSON null is no string it reads.
    private static void Optional(Utf8JsonWriter json, string name, string? value)
    {
        if (value is null)
        {
            return;
        }

        json.WriteString(name, value);
    }

    // The id of the plan, from the name of the session: lower-case letters, digits and
    // dashes, at most the most characters an id may hold. Every other character becomes a
    // dash, so the plan of a session always has one id.
    private static string Id(string session)
    {
        Span<char> id = stackalloc char[PlanContract.MaxIdChars];
        string named = "journal-" + session.ToLowerInvariant();
        int length = Math.Min(named.Length, PlanContract.MaxIdChars);
        for (int index = 0; index < length; index++)
        {
            char character = named[index];
            id[index] = char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '-'
                ? character
                : '-';
        }

        return id[..length].ToString();
    }
}
