using System.Globalization;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

// The comparison of the answer of a step with its expectation: exit 3 and
// 4 that the step did not expect are errors; any other difference is a fail, named by its why.
// An answer of a frame that went is a fail whatever the step expects.
// Every why is a word of the reason table; inside a
// check the rows that hold there alone apply too (an open with a server error, a busy host, a
// lost login, an ambiguous address), and plan run keeps the words it printed before.
internal static class StepJudge
{
    // The verdict of one answer of a step.
    internal static StepVerdict Judge(PlanStep step, int code, string line, bool inCheck = false)
    {
        PlanExpect expect = step.Expect;
        if (IsSiteError(step, code, line, inCheck))
        {
            return StepVerdict.Error(Reason.SiteError);
        }

        // An address in a frame that went looked at nothing: it never meets an expectation, not
        // even an exit 1 that wants the element absent.
        if (string.Equals(AnswerReading.Miss(line), Reason.FrameGone, StringComparison.Ordinal))
        {
            return StepVerdict.Fail(Reason.FrameGone, Want(step) ?? "exit 0");
        }

        if (code == expect.Exit)
        {
            return expect.ComparesAnswer ? Compare(step, line) : StepVerdict.Pass;
        }

        if (Unexpected(code, line, inCheck) is { } unexpected)
        {
            return unexpected;
        }

        if (expect.Exit is { } exit)
        {
            return StepVerdict.Fail(
                AnswerReading.Miss(line) ?? Reason.Exit, "exit " + exit.ToString(CultureInfo.InvariantCulture));
        }

        if (expect.ComparesAnswer)
        {
            return Compare(step, line);
        }

        return code is (int)ExitCode.Ok
            ? StepVerdict.Pass
            : StepVerdict.Fail(AnswerReading.Miss(line) ?? Reason.Exit, "exit 0");
    }

    // Inside a check, an open answered with a status 500-599 is the site's error, unless the
    // step expects a status. Plain open and plan run keep exit 0.
    private static bool IsSiteError(PlanStep step, int code, string line, bool inCheck)
    {
        return inCheck && code is (int)ExitCode.Ok && step.Command is "open" && step.Expect.Status is null
            && Reason.IsServerError(line);
    }

    // An exit 2, 3 or 4 the step did not expect, named by the reason table; null for any other
    // exit. 3 and 4 are errors; 2 is a fail: the host refused the words at run time (a bad
    // selector, an unknown ref), so the plan is wrong.
    private static StepVerdict? Unexpected(int code, string line, bool inCheck)
    {
        return code switch
        {
            (int)ExitCode.Unavailable or (int)ExitCode.Timeout => StepVerdict.Error(Reason.Of(code, line, inCheck) ?? Reason.Site),
            (int)ExitCode.Usage => StepVerdict.Fail(Reason.Of(code, line, inCheck) ?? Reason.Usage),
            _ => null,
        };
    }

    // What a step wants, for the verdict file of a check: the want of its
    // expectation also when it passed; null for a step that expects nothing of its answer.
    internal static string? Want(PlanStep step)
    {
        PlanExpect expect = step.Expect;
        string? compared = step.Command switch
        {
            "get" when expect.Rows is { } exact => exact.ToString(CultureInfo.InvariantCulture) + " rows",
            "get" when expect.MinRows is { } min => "at least " + min.ToString(CultureInfo.InvariantCulture) + " rows",
            "get" when expect.Value is { } value => value,
            "get" when expect.Num is { } num => NumWant(num, expect.Tol),
            "get" when expect.Not is { } not => "not " + not,
            "net" when expect.Value is { } value => step.Path + "=" + value,
            "net" when expect.Count is { } count => count.ToString(CultureInfo.InvariantCulture) + " matches",
            "net" or "open" when expect.Status is { } status => "status " + status.ToString(CultureInfo.InvariantCulture),
            "errors" when expect.ComparesAnswer => ErrorsWant(expect),
            "cache" when expect.Stale is { } stale => "stale=" + stale,
            "find" when expect.ComparesAnswer => FindWant(expect),
            _ => null,
        };
        return compared ?? (expect.Exit is { } exit ? "exit " + exit.ToString(CultureInfo.InvariantCulture) : null);
    }

    // The want of a number with its tolerance.
    private static string NumWant(decimal num, decimal tol)
    {
        return num.ToString(CultureInfo.InvariantCulture)
            + (tol is 0 ? string.Empty : " ±" + tol.ToString(CultureInfo.InvariantCulture));
    }

    // The want of an errors.
    private static string ErrorsWant(PlanExpect expect)
    {
        return "at most " + (expect.Console ?? 0).ToString(CultureInfo.InvariantCulture) + " console, "
            + (expect.Page ?? 0).ToString(CultureInfo.InvariantCulture) + " page";
    }

    // The want of a find.
    private static string FindWant(PlanExpect expect)
    {
        return expect.Count is { } exact
            ? exact.ToString(CultureInfo.InvariantCulture) + " matches"
            : "at least " + (expect.Min ?? 0).ToString(CultureInfo.InvariantCulture) + " matches";
    }

    // The answer compared with the content of the expectation.
    private static StepVerdict Compare(PlanStep step, string line)
    {
        return step.Command switch
        {
            "open" => Open(step.Expect, line),
            "get" => Get(step.Expect, line),
            "net" => Net(step, line),
            "errors" => Errors(step.Expect, line),
            "cache" => Cache(step.Expect, line),
            "find" => Find(step.Expect, line),
            _ => StepVerdict.Pass,
        };
    }

    // An open that expects a status: the status its answer names is that one.
    private static StepVerdict Open(PlanExpect expect, string line)
    {
        return expect.Status is not { } status || Reason.OpenStatus(line) == status
            ? StepVerdict.Pass
            : StepVerdict.Fail(Reason.Value, "status " + status.ToString(CultureInfo.InvariantCulture));
    }

    // A get: the rows of a grid, or the quote of a value: not a value, a value or a number.
    private static StepVerdict Get(PlanExpect expect, string line)
    {
        if (expect.Rows is not null || expect.MinRows is not null)
        {
            return Rows(expect, line);
        }

        string? text = AnswerReading.Quote(line, out bool cut);
        StepVerdict verdict = expect.Not is { } not ? Not(not, text, cut, line) : StepVerdict.Pass;
        if (verdict.Status is not StepStatus.Pass)
        {
            return verdict;
        }

        if (expect.Value is { } value)
        {
            return Value(value, text, cut, line);
        }

        return expect.Num is { } num ? Num(num, expect.Tol, text, cut, line) : StepVerdict.Pass;
    }

    // The rows of a grid: exact, or at least.
    private static StepVerdict Rows(PlanExpect expect, string line)
    {
        string want = expect.Rows is { } exact
            ? exact.ToString(CultureInfo.InvariantCulture) + " rows"
            : "at least " + expect.MinRows!.Value.ToString(CultureInfo.InvariantCulture) + " rows";
        int? rows = AnswerReading.Rows(line);
        if (rows is not { } got)
        {
            return StepVerdict.Fail(Missed(line, "rows"), want);
        }

        bool met = (expect.Rows is null || got == expect.Rows) && (expect.MinRows is null || got >= expect.MinRows);
        return met ? StepVerdict.Pass : StepVerdict.Fail("rows", want);
    }

    // Not a value: a cut quote never equals, so it is never the text the step must not answer.
    private static StepVerdict Not(string not, string? text, bool cut, string line)
    {
        if (text is null)
        {
            return StepVerdict.Fail(Missed(line, "value"), "not " + not);
        }

        return !cut && string.Equals(text, not, StringComparison.Ordinal)
            ? StepVerdict.Fail("value", "not " + not)
            : StepVerdict.Pass;
    }

    // A value: the unquoted text, exact; a cut quote never equals.
    private static StepVerdict Value(string value, string? text, bool cut, string line)
    {
        if (text is null)
        {
            return StepVerdict.Fail(Missed(line, "value"), value);
        }

        if (cut)
        {
            return StepVerdict.Fail("cut", value);
        }

        return string.Equals(text, value, StringComparison.Ordinal) ? StepVerdict.Pass : StepVerdict.Fail("value", value);
    }

    // A number: the text read as a shown number (plain, % or K/M/B), within the tolerance.
    private static StepVerdict Num(decimal num, decimal tol, string? text, bool cut, string line)
    {
        string want = num.ToString(CultureInfo.InvariantCulture)
            + (tol is 0 ? string.Empty : " ±" + tol.ToString(CultureInfo.InvariantCulture));
        if (text is null)
        {
            return StepVerdict.Fail(Missed(line, "num"), want);
        }

        if (cut)
        {
            return StepVerdict.Fail("cut", want);
        }

        bool parsed = ShownNumber.TryRead(text, out decimal got, out decimal half);
        return parsed && Within(got, half, num, tol) ? StepVerdict.Pass : StepVerdict.Fail("num", want);
    }

    // Tells whether the page's number, with the whole range of half on either side, lies within
    // the tolerance of the wanted one; a range (half above 0) never passes a tolerance of 0. The
    // page's number may be any decimal (decimal.MinValue too): a difference that overflows the
    // decimal is far outside any tolerance, never an exception.
    private static bool Within(decimal got, decimal half, decimal num, decimal tol)
    {
        try
        {
            return Math.Abs(got - num) + half <= tol;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    // A net: the count of the matches, the status and the JSON path value of every match. The
    // count is the head of the answer and holds with a spill; a status or a value holds only when
    // the answer lists every match, as a match that spilled was not seen.
    private static StepVerdict Net(PlanStep step, string line)
    {
        PlanExpect expect = step.Expect;
        NetReading? reading = AnswerReading.Net(line, step.Path);
        if (expect.Count is { } count)
        {
            string want = count.ToString(CultureInfo.InvariantCulture) + " matches";
            if (reading is null || reading.Count != count)
            {
                return StepVerdict.Fail(reading is null ? "net" : "count", want);
            }
        }

        if (expect.Status is { } status)
        {
            string want = "status " + status.ToString(CultureInfo.InvariantCulture);
            if (!Every(reading, match => match.Status == status))
            {
                return StepVerdict.Fail("net", want);
            }
        }

        if (expect.Value is { } value)
        {
            string want = step.Path + "=" + value;
            if (!Every(reading, match => match.Value is { } token && AnswerReading.NetValueMeets(token, value)))
            {
                return StepVerdict.Fail("net", want);
            }
        }

        return StepVerdict.Pass;
    }

    // Tells whether the net answer lists at least one match, every match it counts, and each of
    // them holds: a reading that could not be read or whose rest spilled never holds.
    private static bool Every(NetReading? reading, Func<NetReading.Match, bool> holds) =>
        reading is { Whole: true, Matches.Count: > 0 } && reading.Matches.All(holds);

    // An errors: at most the console and the page errors since the last mark.
    private static StepVerdict Errors(PlanExpect expect, string line)
    {
        string want = "at most " + (expect.Console ?? 0).ToString(CultureInfo.InvariantCulture) + " console, "
            + (expect.Page ?? 0).ToString(CultureInfo.InvariantCulture) + " page";
        (int Console, int Page)? counts = AnswerReading.Errors(line);
        bool met = counts is { } got
            && (expect.Console is null || got.Console <= expect.Console)
            && (expect.Page is null || got.Page <= expect.Page);
        return met ? StepVerdict.Pass : StepVerdict.Fail("errors", want);
    }

    // A cache: stale yes or no.
    private static StepVerdict Cache(PlanExpect expect, string line)
    {
        return expect.Stale is null || string.Equals(AnswerReading.Stale(line), expect.Stale, StringComparison.Ordinal)
            ? StepVerdict.Pass
            : StepVerdict.Fail("stale", "stale=" + expect.Stale);
    }

    // A find: the count of the matches, exact or at least.
    private static StepVerdict Find(PlanExpect expect, string line)
    {
        int? count = AnswerReading.Find(line);
        string want = expect.Count is { } exact
            ? exact.ToString(CultureInfo.InvariantCulture) + " matches"
            : "at least " + (expect.Min ?? 0).ToString(CultureInfo.InvariantCulture) + " matches";
        bool met = count is { } got && (expect.Count is null || got == expect.Count) && (expect.Min is null || got >= expect.Min);
        if (met)
        {
            return StepVerdict.Pass;
        }

        return StepVerdict.Fail(count is 0 ? AnswerReading.Miss(line) ?? "count" : "count", want);
    }

    // The why of an answer that could not be read: the address missed, or the key's own why.
    private static string Missed(string line, string why) => AnswerReading.Miss(line) ?? why;
}
