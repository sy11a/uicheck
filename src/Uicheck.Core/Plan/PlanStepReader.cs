using System.Text.Json;

namespace Uicheck.Core.Plan;

// The reading of one step of a plan and of its expectation: the command must be on
// the allow-list, the step holds exactly the fields its command takes, and the expectation only
// the keys that apply to its command.
internal static class PlanStepReader
{
    // The keys a step may hold.
    private static readonly string[] _stepKeys =
        ["id", "cmd", "addr", "value", "glob", "path", "expect", "src", "keep", "intent"];

    // The keys a step of the plan of a check may hold besides: the premise it rests on, and the
    // effect of an act or a press. A plan run refuses both.
    private static readonly string[] _checkStepKeys = [.. _stepKeys, "premise", "effect"];

    // The keys of an expectation, for every command and for each command.
    private static readonly string[] _anyKeys = ["exit", "within_s"];
    private static readonly Dictionary<string, string[]> _commandKeys = new(StringComparer.Ordinal)
    {
        ["open"] = ["status"],
        ["get"] = ["value", "not", "num", "tol", "rows", "min_rows"],
        ["net"] = ["status", "count", "value"],
        ["errors"] = ["console", "page"],
        ["cache"] = ["stale"],
        ["find"] = ["count", "min"],
    };

    // Reads one step of a phase; a step of the plan of a check may hold its premise and its effect.
    internal static PlanStep Read(JsonElement element, PlanPhase phase, bool checkKeys = false)
    {
        if (element.ValueKind is not JsonValueKind.Object)
        {
            throw new PlanRefusedException("a step is not an object");
        }

        string id = StepId(element);
        string where = "step " + id;
        PlanJson.Keys(element, where, checkKeys ? _checkStepKeys : _stepKeys);
        if (element.TryGetProperty("intent", out _))
        {
            throw new PlanRefusedException(where + " is intent-only");
        }

        string command = PlanJson.Text(element, "cmd", where, 16, required: true)!;
        if (!PlanContract.Commands.Contains(command, StringComparer.Ordinal))
        {
            throw new PlanRefusedException(
                where + ": cmd " + PlanJson.Name(command) + " is not allowed (" + string.Join(' ', PlanContract.Commands) + ")");
        }

        PlanStep step = new()
        {
            Id = id,
            Phase = phase,
            Command = command,
            Addr = PlanJson.Text(element, "addr", where, PlanContract.MaxFieldChars),
            Value = PlanJson.Text(element, "value", where, PlanContract.MaxFieldChars),
            Glob = PlanJson.Text(element, "glob", where, PlanContract.MaxFieldChars),
            Path = PlanJson.Text(element, "path", where, PlanContract.MaxPathChars),
            Src = PlanJson.Text(element, "src", where, PlanContract.MaxSrcChars),
            Keep = PlanJson.Flag(element, "keep", where),
            Premise = PlanJson.Text(element, "premise", where, PlanContract.MaxStepIdChars),
            Effect = PlanJson.Text(element, "effect", where, PlanContract.MaxStepIdChars),
        };
        CheckFields(step, where);
        if (step.Path is { } jsonPath && PlanPlaceholders.IsSecretLike(jsonPath))
        {
            throw new PlanRefusedException(where + ": a secret-like net path is refused");
        }

        if (element.TryGetProperty("expect", out JsonElement expect))
        {
            if (phase is PlanPhase.Evidence)
            {
                throw new PlanRefusedException(where + ": evidence takes no expect");
            }

            step.Expect = ReadExpect(expect, step, where);
        }

        return step;
    }

    // The id of a step: a safe word.
    private static string StepId(JsonElement element)
    {
        if (!element.TryGetProperty("id", out JsonElement value) || value.ValueKind is not JsonValueKind.String
            || !PlanJson.IsWord(value.GetString()!, PlanContract.MaxStepIdChars))
        {
            throw new PlanRefusedException("a step needs an id of 1-32 letters, digits, '_', '-' or '.'");
        }

        return value.GetString()!;
    }

    // The fields of the step are exactly the ones its command takes.
    private static void CheckFields(PlanStep step, string where)
    {
        (bool addr, bool value, bool glob, bool path, string takes) = step.Command switch
        {
            "open" or "get" or "act" or "hover" or "shot" => (true, false, false, false, "addr"),
            "set" => (true, true, false, false, "addr and value"),
            "press" => (step.Addr is not null, true, false, false, "value (the key) and maybe addr"),
            "tab" => (step.Value is "new" or "close", true, false, false, "value t<n>, or new or close with addr"),
            "net" => (false, false, true, step.Path is not null, "glob and maybe path"),
            "find" => (false, true, false, false, "value (the text)"),
            "frame" => (false, true, false, false, "value (top, #<id> or a frame name)"),
            "dialog" => (false, true, false, false, "accept or dismiss"),
            _ => (false, false, false, false, "no fields"),
        };

        bool fits = (step.Addr is not null) == addr
            && (step.Value is not null) == value
            && (step.Glob is not null) == glob
            && (step.Path is not null) == path;
        if (fits)
        {
            return;
        }

        throw new PlanRefusedException(where + ": " + step.Command + " takes " + takes);
    }

    // The expectation of the step.
    private static PlanExpect ReadExpect(JsonElement expect, PlanStep step, string where)
    {
        string[] own = _commandKeys.TryGetValue(step.Command, out string[]? keys) ? keys : [];
        PlanJson.Keys(expect, where + " expect", [.. _anyKeys, .. own]);

        decimal? within = PlanJson.Number(expect, "within_s", where);
        if (within is { } seconds && (seconds <= 0 || seconds > 30m))
        {
            throw new PlanRefusedException(where + ": within_s takes more than 0 and at most 30");
        }

        if (within is not null && !step.IsRead)
        {
            throw new PlanRefusedException(where + ": within_s is for reads only (" + string.Join(' ', PlanContract.Reads) + ")");
        }

        string? stale = PlanJson.Text(expect, "stale", where, 3);
        if (stale is not (null or "yes" or "no"))
        {
            throw new PlanRefusedException(where + ": stale takes yes or no");
        }

        PlanExpect read = new()
        {
            Exit = PlanJson.Whole(expect, "exit", where, 0, 4),
            Value = PlanJson.Text(expect, "value", where, PlanContract.MaxFieldChars),
            Not = PlanJson.Text(expect, "not", where, PlanContract.MaxFieldChars),
            Num = PlanJson.Number(expect, "num", where),
            Tol = PlanJson.Number(expect, "tol", where) ?? 0,
            Rows = PlanJson.Whole(expect, "rows", where, 0, int.MaxValue),
            MinRows = PlanJson.Whole(expect, "min_rows", where, 0, int.MaxValue),
            Status = PlanJson.Whole(expect, "status", where, 100, 599),
            Count = PlanJson.Whole(expect, "count", where, 0, int.MaxValue),
            Min = PlanJson.Whole(expect, "min", where, 0, int.MaxValue),
            Console = PlanJson.Whole(expect, "console", where, 0, int.MaxValue),
            Page = PlanJson.Whole(expect, "page", where, 0, int.MaxValue),
            Stale = stale,
            WithinSeconds = within is { } w ? (double)w : null,
        };
        Check(read, expect, step, where);
        return Defaults(read, expect, step);
    }

    // The rules between the keys of an expectation.
    private static void Check(PlanExpect read, JsonElement expect, PlanStep step, string where)
    {
        if (read.Exit is 2)
        {
            throw new PlanRefusedException(where + ": exit 2 is never a step's exit (a usage error refuses the plan)");
        }

        if (read.Tol < 0 || (expect.TryGetProperty("tol", out _) && read.Num is null))
        {
            throw new PlanRefusedException(where + ": tol takes num and a number of 0 or more");
        }

        CheckOfCommand(read, step, where);
    }

    // The rules of an expectation that hold for one command alone.
    private static void CheckOfCommand(PlanExpect read, PlanStep step, string where)
    {
        // An open names the status of its page from 400 on only (the status it expects is
        // a page the site answers with an error).
        if (step.Command is "open" && read.Status is < 400)
        {
            throw new PlanRefusedException(where + ": an open's status takes 400-599");
        }

        if (read.Value is not null && step.Command is "net" && step.Path is null)
        {
            throw new PlanRefusedException(where + ": a net value needs the step's path");
        }

        int reads = (read.Value is null ? 0 : 1) + (read.Num is null ? 0 : 1) + (read.Rows is null ? 0 : 1)
            + (read.MinRows is null ? 0 : 1);
        if (step.Command is not "get" || reads <= 1)
        {
            return;
        }

        throw new PlanRefusedException(where + ": a get compares one of value, num, rows or min_rows");
    }

    // The defaults of an expectation: errors counts default to 0 console and 0 page each (an
    // expect of {} is 0/0), unless the expectation gives only an exit code.
    private static PlanExpect Defaults(PlanExpect read, JsonElement expect, PlanStep step)
    {
        bool onlyExit = read.Console is null && read.Page is null && expect.TryGetProperty("exit", out _);
        if (step.Command is not "errors" || onlyExit)
        {
            return read;
        }

        return new PlanExpect
        {
            Exit = read.Exit,
            Console = read.Console ?? 0,
            Page = read.Page ?? 0,
            WithinSeconds = read.WithinSeconds,
        };
    }
}
