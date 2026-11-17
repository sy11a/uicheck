using System.Globalization;
using Uicheck.Core.Output;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

// The comparison of the answer of a step with its expectation (section 2, section 5): exit 3 and
// 4 that the step did not expect are errors; any other difference is a fail, named by its why.
internal static class StepJudge
{
    // The verdict of one answer of a step.
    internal static StepVerdict Judge(PlanStep step, int code, string line)
    {
        PlanExpect expect = step.Expect;
        if (code == expect.Exit)
        {
            return expect.ComparesAnswer ? Compare(step, line) : StepVerdict.Pass;
        }

        switch (code)
        {
            case (int)ExitCode.Unavailable:
                return StepVerdict.Error("site");
            case (int)ExitCode.Timeout:
                return StepVerdict.Error("timeout");
            case (int)ExitCode.Usage:
                // The host refused the words at run time (a bad selector, an unknown ref): the
                // plan is wrong, a fail of the step.
                return StepVerdict.Fail("usage");
        }

        if (expect.Exit is { } exit)
        {
            return StepVerdict.Fail(
                AnswerReading.Miss(line) ?? "exit", "exit " + exit.ToString(CultureInfo.InvariantCulture));
        }

        if (expect.ComparesAnswer)
        {
            return Compare(step, line);
        }

        return code is (int)ExitCode.Ok ? StepVerdict.Pass : StepVerdict.Fail(AnswerReading.Miss(line) ?? "exit", "exit 0");
    }

    // The answer compared with the content of the expectation.
    private static StepVerdict Compare(PlanStep step, string line)
    {
        return step.Command switch
        {
            "get" => Get(step.Expect, line),
            "net" => Net(step, line),
            "errors" => Errors(step.Expect, line),
            "cache" => Cache(step.Expect, line),
            "find" => Find(step.Expect, line),
            _ => StepVerdict.Pass,
        };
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

    // A number: the text parsed invariant with its group commas dropped, within the tolerance.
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

        bool parsed = decimal.TryParse(
            text.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint
                | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture,
            out decimal got);
        return parsed && Within(got, num, tol) ? StepVerdict.Pass : StepVerdict.Fail("num", want);
    }

    // Tells whether the page's number lies within the tolerance of the wanted one. The page's
    // number may be any decimal (decimal.MinValue too): a difference that overflows the decimal
    // is far outside any tolerance, never an exception.
    private static bool Within(decimal got, decimal num, decimal tol)
    {
        try
        {
            return Math.Abs(got - num) <= tol;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    // A net: the count of the matches, the status and the JSON path value of every listed match.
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
            if (reading is null || reading.Matches.Count is 0 || reading.Matches.Any(match => match.Status != status))
            {
                return StepVerdict.Fail("net", want);
            }
        }

        if (expect.Value is { } value)
        {
            string want = step.Path + "=" + value;
            if (reading is null || reading.Matches.Count is 0
                || reading.Matches.Any(match => match.Value is not { } token || !string.Equals(AnswerReading.NetValue(token), value, StringComparison.Ordinal)))
            {
                return StepVerdict.Fail("net", want);
            }
        }

        return StepVerdict.Pass;
    }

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
