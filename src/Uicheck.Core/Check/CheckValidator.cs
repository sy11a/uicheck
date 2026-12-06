using System.Globalization;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// The rules of a check beyond its schema: ids used
// once, a premise a step names exists, an effect only on an act or a press, a verify route stands for a main
// step with an expectation and reads only. Each breach refuses the whole check (exit 2). The
// before-read rule is no refusal: it caps the best verdict (no-before), and "before": "none"
// lifts the cap.
internal static class CheckValidator
{
    // Checks the check; a refusal throws. Sets the cap of the best verdict.
    internal static void Validate(CompiledCheck check)
    {
        CompiledPlan plan = check.Plan;
        HashSet<string> premises = UniquePremises(check.Premises);
        UniqueRouteSteps(check.Routes, plan);
        foreach (PlanStep step in plan.All)
        {
            Effect(step);
            Premise(step, premises);
        }

        List<PlanStep> main = [.. plan.Pre, .. plan.Steps];
        for (int index = 0; index < check.Routes.Count; index++)
        {
            Route(check.Routes[index], "verify " + (index + 1).ToString(CultureInfo.InvariantCulture), main);
        }

        // Evidence follows a step of steps only (not pre, a verify route or cleanup).
        Evidence(check.Evidence, [.. plan.Steps]);

        if (check.BeforeNone || NoBefore(main) is not { } capped)
        {
            return;
        }

        check.Cap = CheckContract.NoBefore;
        check.CapStep = capped.Id;
    }

    // Tells whether the step is judged on its answer: a read whose expectation compares it.
    internal static bool IsJudged(PlanStep step) => step.Expect.ComparesAnswer;

    // The tab and frame each main step reads in, as the fact index keeps it (see CheckScope).
    internal static IReadOnlyList<string?> FactScopes(CompiledCheck check, Func<string, string> unfill) =>
        CheckScope.OfFacts(check, unfill);

    // The tab each main step runs in (pre, then steps), as the scope walk tells it (see CheckScope).
    internal static IReadOnlyList<string> Tabs(CompiledCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return [.. CheckScope.Of([.. check.Plan.Pre, .. check.Plan.Steps]).Select(where => where.Tab)];
    }

    // Every premise id is used once; the set of them.
    private static HashSet<string> UniquePremises(IReadOnlyList<CheckPremise> premises)
    {
        HashSet<string> ids = [with(StringComparer.Ordinal)];
        foreach (CheckPremise premise in premises)
        {
            if (!ids.Add(premise.Id))
            {
                throw new PlanRefusedException("premise " + premise.Id + " is there twice");
            }
        }

        return ids;
    }

    // Every step id of the verify routes is used once, and never by a step of the plan.
    private static void UniqueRouteSteps(IReadOnlyList<CheckRoute> routes, CompiledPlan plan)
    {
        HashSet<string> ids = [with(StringComparer.Ordinal), .. plan.All.Select(step => step.Id)];
        foreach (PlanStep step in routes.SelectMany(route => route.Steps))
        {
            if (!ids.Add(step.Id))
            {
                throw new PlanRefusedException("verify step " + step.Id + " is there twice");
            }
        }
    }

    // The effect of a step: "read", and on an act or a press alone.
    private static void Effect(PlanStep step)
    {
        if (step.Effect is null)
        {
            return;
        }

        if (step.Command is not ("act" or "press"))
        {
            throw new PlanRefusedException("step " + step.Id + ": effect is for an act or a press only");
        }

        if (step.Effect is "read")
        {
            return;
        }

        throw new PlanRefusedException("step " + step.Id + ": effect takes read");
    }

    // The premise a step names is a premise of the check.
    private static void Premise(PlanStep step, HashSet<string> premises)
    {
        if (step.Premise is null || premises.Contains(step.Premise))
        {
            return;
        }

        throw new PlanRefusedException(
            "step " + step.Id + ": premise " + PlanJson.Name(step.Premise) + " names no premise of the check");
    }

    // An evidence id is used once; its after names a main step, or is "end".
    private static void Evidence(IReadOnlyList<CheckEvidence> evidence, List<PlanStep> main)
    {
        HashSet<string> ids = [with(StringComparer.Ordinal)];
        foreach (CheckEvidence shot in evidence)
        {
            if (!ids.Add(shot.Id))
            {
                throw new PlanRefusedException("evidence " + shot.Id + " is there twice");
            }

            if (shot.After is not CheckContract.EvidenceEnd
                && !main.Exists(step => string.Equals(step.Id, shot.After, StringComparison.Ordinal)))
            {
                throw new PlanRefusedException("evidence " + shot.Id + ": after " + shot.After + " names no main step");
            }
        }
    }

    // A verify route stands for a main step with an expectation, and its steps only read.
    private static void Route(CheckRoute route, string where, List<PlanStep> main)
    {
        bool stands = main.Exists(step => string.Equals(step.Id, route.For, StringComparison.Ordinal) && IsJudged(step));
        if (!stands)
        {
            throw new PlanRefusedException(where + ": for " + route.For + " names no main step with an expectation");
        }

        foreach (PlanStep step in route.Steps)
        {
            if (!step.IsRead)
            {
                throw new PlanRefusedException(
                    where + ": step " + step.Id + " is not a read (" + string.Join(' ', PlanContract.Reads) + ")");
            }
        }

        // A route that compares nothing of the fact would agree on any exit 0: it needs
        // a step whose expectation compares an answer, other than errors or cache,
        // and that some answer could fail (an always-met expectation compares nothing).
        if (!route.Steps.Any(step => IsJudged(step) && step.Command is not ("errors" or "cache") && !AlwaysMet(step)))
        {
            throw new PlanRefusedException(where + ": no step compares an answer of the fact (errors and cache do not count)");
        }
    }

    // Tells whether every readable answer meets the step's expectation: a get whose rows take at
    // least 0 (the rows branch then is the whole judgement: a not beside it is not read), a find
    // that takes at least 0 matches and no exact count.
    private static bool AlwaysMet(PlanStep step)
    {
        PlanExpect expect = step.Expect;
        return step.Command switch
        {
            "get" => expect.MinRows is 0 && expect.Rows is null,
            "find" => expect.Min is 0 && expect.Count is null,
            _ => false,
        };
    }

    // The first judged step that follows a write with no read of its address, in its tab and its
    // frame, before the first write whose expectation differs from its own; null when every
    // judged step after a write has one, or the plan writes nothing. errors and cache read the
    // session, not an address: they are not facts of the change and the rule leaves them out. A
    // tab or a frame the steps cannot tell matches no other (see CheckScope).
    private static PlanStep? NoBefore(List<PlanStep> main)
    {
        int firstWrite = main.FindIndex(step => step.IsWrite);
        if (firstWrite < 0)
        {
            return null;
        }

        IReadOnlyList<CheckScope.Where> scopes = CheckScope.Of(main);
        for (int index = firstWrite + 1; index < main.Count; index++)
        {
            PlanStep step = main[index];
            if (!IsJudged(step) || Address(step) is not { } address)
            {
                continue;
            }

            PlanExpect want = Fact(step.Expect);
            string? scope = scopes[index].Of(step);
            bool covered = Enumerable.Range(0, firstWrite).Any(earlier => IsJudged(main[earlier])
                && string.Equals(Address(main[earlier]), address, StringComparison.Ordinal)
                && string.Equals(scopes[earlier].Of(main[earlier]), scope, StringComparison.Ordinal)
                && Fact(main[earlier].Expect) != want);
            if (!covered)
            {
                return step;
            }
        }

        return null;
    }

    // The address of a read as plan text: the command and its fields; null for errors and cache.
    private static string? Address(PlanStep step)
    {
        return step.Command switch
        {
            "get" => "get " + step.Addr,
            "net" => "net " + step.Glob + "\n" + step.Path,
            "find" => "find " + step.Value,
            _ => null,
        };
    }

    // What an expectation says of the fact: its compared values, without its exit and its wait.
    private static PlanExpect Fact(PlanExpect expect) => expect with { Exit = null, WithinSeconds = null };
}
