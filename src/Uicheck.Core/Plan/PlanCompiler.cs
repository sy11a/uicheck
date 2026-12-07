using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Uicheck.Core.Host;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Plan;

/// <summary>
/// The validation of a plan <c>uicheck-plan/1</c>: the plan is data, read by a
/// strict schema. An unknown key, a duplicate key, a wrong type, a step over a cap, a command off
/// the allow-list, an unknown placeholder, a secret-like data key, or a step whose words the parser
/// of the command line refuses: each refuses the whole plan, before any step runs.
/// </summary>
public static class PlanCompiler
{
    // The keys of a plan.
    private static readonly string[] _planKeys =
        ["contract", "id", "site", "targets", "briefKey", "limits", "data", "pre", "steps", "cleanup", "evidence"];

    // The keys of the limits.
    private static readonly string[] _limitKeys = ["steps", "run_s", "out_chars", "on_fail"];

    /// <summary>
    /// Validates the bytes of a plan file.
    /// </summary>
    /// <param name="bytes">The bytes of the plan file, read once.</param>
    /// <param name="options">What the command line adds.</param>
    /// <param name="parser">The parser of the command line, through which every step's words pass.</param>
    /// <returns>The compiled plan, or the line of its refusal.</returns>
    public static PlanCompileResult Compile(ReadOnlyMemory<byte> bytes, PlanCompileOptions options, IPlanParser parser)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(parser);
        try
        {
            return PlanCompileResult.Passed(Read(bytes, options, parser));
        }
        catch (PlanRefusedException refusal)
        {
            return PlanCompileResult.Refused(refusal.Message);
        }
    }

    // The plan read and checked; a refusal throws.
    private static CompiledPlan Read(ReadOnlyMemory<byte> bytes, PlanCompileOptions options, IPlanParser parser)
    {
        if (bytes.Length > PlanContract.MaxPlanBytes)
        {
            throw new PlanRefusedException("the plan is over 64 KB");
        }

        using JsonDocument document = Parse(bytes);
        JsonElement root = document.RootElement;
        Contract(root);
        PlanJson.Keys(root, string.Empty, _planKeys);
        (string id, string planSite, string? briefKey) = Head(root);
        List<string> targets = Targets(root);
        (int stepCap, int runSeconds, int outChars, bool keepGoing) = Limits(root);
        Dictionary<string, string> data = Data(root);
        bool check = options.CheckSteps;
        List<PlanStep> pre = Phase(root, "pre", PlanPhase.Pre, PlanContract.MaxSteps, check);
        List<PlanStep> steps = Phase(root, "steps", PlanPhase.Steps, PlanContract.MaxSteps, check);
        List<PlanStep> evidence = Phase(root, "evidence", PlanPhase.Evidence, PlanContract.MaxSideSteps, check);
        List<PlanStep> cleanup = Phase(root, "cleanup", PlanPhase.Cleanup, PlanContract.MaxSideSteps, check);
        Counts(pre, steps, stepCap, options.From);
        UniqueIds([.. pre, .. steps, .. evidence, .. cleanup]);

        string nonce = options.Nonce ?? PlanPlaceholders.NewNonce();
        string runId = "r-" + options.Now.UtcDateTime.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) + "-" + nonce;
        Dictionary<string, string> values = PlanPlaceholders.Values(data, nonce, runId);
        foreach (PlanStep step in pre.Concat(steps).Concat(evidence).Concat(cleanup))
        {
            Bind(step, values, targets, parser);
        }

        return new CompiledPlan
        {
            Id = id,
            Site = options.Site ?? planSite,
            SessionName = options.Session,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes.Span)),
            RunId = runId,
            From = options.From,
            ResumedFrom = options.ResumedFrom,
            OutChars = outChars,
            BriefKey = briefKey,
            RunTime = TimeSpan.FromSeconds(runSeconds),
            Continue = keepGoing,
            Pre = pre,
            Steps = steps,
            Evidence = evidence,
            Cleanup = cleanup,
            Values = values,
        };
    }

    // A step of a second route of a check bound as the plan's own steps are: the placeholders of
    // the plan filled in, its words through the parser of the command line (a route step only
    // reads, so it never opens).
    internal static void BindRouteStep(PlanStep step, CompiledPlan plan, IPlanParser parser) =>
        Bind(step, new Dictionary<string, string>(plan.Values, StringComparer.Ordinal), [], parser);

    // The id, the site and the brief key of the plan.
    private static (string Id, string Site, string? BriefKey) Head(JsonElement root)
    {
        string id = PlanJson.Text(root, "id", string.Empty, PlanContract.MaxIdChars, required: true)!;
        if (!IsPlanId(id) || !HostSession.IsValidName(PlanContract.SessionPrefix + id))
        {
            throw new PlanRefusedException("id takes 1-48 of [a-z0-9-]");
        }

        string site = PlanJson.Text(root, "site", string.Empty, 64, required: true)!;
        if (!SiteName.IsValid(site))
        {
            throw new PlanRefusedException("site is not a site name");
        }

        string? briefKey = PlanJson.Text(root, "briefKey", string.Empty, PlanContract.MaxBriefKeyChars);
        if (briefKey is not null && !IsPrintableAscii(briefKey))
        {
            throw new PlanRefusedException("briefKey takes printable ASCII without spaces");
        }

        return (id, site, briefKey);
    }

    // The counts of the main phases, and the step a resume names.
    private static void Counts(List<PlanStep> pre, List<PlanStep> steps, int stepCap, string? from)
    {
        if (pre.Count + steps.Count > stepCap)
        {
            throw new PlanRefusedException(string.Create(
                CultureInfo.InvariantCulture, $"pre and steps hold {pre.Count + steps.Count} steps; the cap is {stepCap}"));
        }

        if (steps.Count is 0)
        {
            throw new PlanRefusedException("steps is empty");
        }

        if (from is null || steps.Exists(step => string.Equals(step.Id, from, StringComparison.Ordinal)))
        {
            return;
        }

        throw new PlanRefusedException("--from names no step of steps");
    }

    // A step bound for its run: its placeholders filled in, the target of an open checked, and its
    // words through the parser of the command line.
    private static void Bind(PlanStep step, Dictionary<string, string> values, List<string> targets, IPlanParser parser)
    {
        Fill(step, values);

        // The secret-like check of a net path runs again on the filled path: a placeholder never
        // carries a secret-like path past the reader of the step.
        if (step.Path is { } path && PlanPlaceholders.IsSecretLike(path))
        {
            throw new PlanRefusedException("step " + step.Id + ": a secret-like net path is refused");
        }

        if (step.Command is "open")
        {
            CheckOpen(step, targets);
        }

        // The key of a press fits the grammar of keys once its placeholders are filled in: a
        // key the browser would refuse refuses the plan. The key is not echoed.
        if (step.Command is "press" && !PressKey.IsValid(step.Value))
        {
            throw new PlanRefusedException("step " + step.Id + ": bad key");
        }

        if (step.Command is "tab")
        {
            CheckTab(step, targets);
        }

        // A frame step names a frame the command takes once its placeholders are filled in. The
        // words are not echoed.
        if (step.Command is "frame" && !FrameWords.Fit([step.Value ?? string.Empty]))
        {
            throw new PlanRefusedException("step " + step.Id + ": " + FrameWords.Refused);
        }

        // A dialog step arms accept or dismiss, exactly, once its placeholders are filled in: a plan
        // gives a prompt no text.
        if (step.Command is "dialog" && !DialogWords.FitStep(step.Value))
        {
            throw new PlanRefusedException("step " + step.Id + ": " + DialogWords.StepRefused);
        }

        // A glob that reads like the option of the net that reads every tab would switch the
        // mode of the step: a plan reads the current tab only.
        if (step.Command is "net" && string.Equals(step.Glob, "--all-tabs", StringComparison.Ordinal))
        {
            throw new PlanRefusedException("step " + step.Id + ": the glob --all-tabs is refused");
        }

        Words(step, parser);
    }

    // The JSON of the plan: strict, no comments, no trailing commas, a small depth. The
    // refusal names the place of the error, never a character of the plan.
    private static JsonDocument Parse(ReadOnlyMemory<byte> json)
    {
        if (json.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            json = json[3..];
        }

        JsonDocumentOptions options = new()
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
            MaxDepth = PlanContract.MaxDepth,
        };
        try
        {
            return JsonDocument.Parse(json, options);
        }
        catch (JsonException exception)
        {
            throw new PlanRefusedException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"not valid JSON (line {exception.LineNumber + 1}, byte {exception.BytePositionInLine + 1})"),
                exception);
        }
    }

    // The contract of the plan: this binary takes uicheck-plan/1 alone.
    private static void Contract(JsonElement root)
    {
        if (root.ValueKind is not JsonValueKind.Object)
        {
            throw new PlanRefusedException("the plan is not an object");
        }

        string? contract = root.TryGetProperty("contract", out JsonElement value) && value.ValueKind is JsonValueKind.String
            ? value.GetString()
            : null;
        if (string.Equals(contract, PlanContract.PlanContractName, StringComparison.Ordinal))
        {
            return;
        }

        string named = contract is { Length: <= 32 } && IsPrintableAscii(contract) ? contract : "(none)";
        throw new PlanRefusedException(
            "unsupported contract " + named + "; this uicheck takes " + PlanContract.PlanContractName);
    }

    // The targets: the screens or pages the plan may open; never a URL with a host.
    private static List<string> Targets(JsonElement root)
    {
        List<string> targets = [];
        foreach (JsonElement item in PlanJson.Items(root, "targets", string.Empty, PlanContract.MaxTargets))
        {
            string? target = item.ValueKind is JsonValueKind.String ? item.GetString() : null;
            if (target is null || target.Length is 0 || target.Length > PlanContract.MaxTargetChars
                || !PlanJson.IsPlainText(target) || !IsRelative(target)
                || target.Contains('?', StringComparison.Ordinal) || target.Contains('#', StringComparison.Ordinal)
                || target.Contains(' ', StringComparison.Ordinal))
            {
                throw new PlanRefusedException("targets takes names or site-relative paths, never a URL host");
            }

            targets.Add(target);
        }

        return targets;
    }

    // The limits of the plan, with their defaults.
    private static (int Steps, int RunSeconds, int OutChars, bool Continue) Limits(JsonElement root)
    {
        if (!root.TryGetProperty("limits", out JsonElement limits))
        {
            return (PlanContract.DefaultSteps, PlanContract.DefaultRunSeconds, PlanContract.DefaultOutChars, false);
        }

        PlanJson.Keys(limits, "limits", _limitKeys);
        string? onFail = PlanJson.Text(limits, "on_fail", "limits", 8);
        if (onFail is not (null or "stop" or "continue"))
        {
            throw new PlanRefusedException("limits: on_fail takes stop or continue");
        }

        return (
            PlanJson.Whole(limits, "steps", "limits", 1, PlanContract.MaxSteps) ?? PlanContract.DefaultSteps,
            PlanJson.Whole(limits, "run_s", "limits", 1, PlanContract.MaxRunSeconds) ?? PlanContract.DefaultRunSeconds,
            PlanJson.Whole(limits, "out_chars", "limits", PlanContract.MinOutChars, PlanContract.MaxOutChars)
                ?? PlanContract.DefaultOutChars,
            onFail is "continue");
    }

    // The data of the plan: names to strings; no key that looks like a secret, none of the built-ins.
    private static Dictionary<string, string> Data(JsonElement root)
    {
        Dictionary<string, string> data = [with(StringComparer.Ordinal)];
        if (!root.TryGetProperty("data", out JsonElement element))
        {
            return data;
        }

        if (element.ValueKind is not JsonValueKind.Object)
        {
            throw new PlanRefusedException("data is not an object");
        }

        foreach (JsonProperty property in element.EnumerateObject())
        {
            string key = property.Name;
            if (!PlanPlaceholders.IsName(key) || key is "nonce" or "run")
            {
                throw new PlanRefusedException("data: a key takes [A-Za-z_][A-Za-z0-9_]{0,31} and is not nonce or run");
            }

            if (PlanPlaceholders.IsSecretLike(key))
            {
                throw new PlanRefusedException("data " + key + ": a secret-like key is refused (login is uicheck login)");
            }

            if (data.Count >= PlanContract.MaxDataEntries)
            {
                throw new PlanRefusedException("data takes at most 32 keys");
            }

            if (!data.TryAdd(key, PlanJson.Text(element, key, "data", PlanContract.MaxFieldChars, required: true)!))
            {
                throw new PlanRefusedException("data: duplicate key " + key);
            }
        }

        return data;
    }

    // The steps of one phase.
    private static List<PlanStep> Phase(JsonElement root, string key, PlanPhase phase, int max, bool check) =>
        [.. PlanJson.Items(root, key, string.Empty, max).Select(item => PlanStepReader.Read(item, phase, check))];

    // Every step id is used once in the whole plan.
    private static void UniqueIds(List<PlanStep> steps)
    {
        HashSet<string> ids = [with(StringComparer.Ordinal)];
        foreach (PlanStep step in steps)
        {
            if (!ids.Add(step.Id))
            {
                throw new PlanRefusedException("step " + step.Id + " is there twice");
            }
        }
    }

    // The placeholders of a step filled in: its fields and the texts it expects.
    private static void Fill(PlanStep step, Dictionary<string, string> values)
    {
        string where = "step " + step.Id;
        step.Addr = Filled(step.Addr, values, where);
        step.Value = Filled(step.Value, values, where);
        step.Glob = Filled(step.Glob, values, where);
        step.Path = Filled(step.Path, values, where);
        step.Expect = step.Expect with
        {
            Value = Filled(step.Expect.Value, values, where),
            Not = Filled(step.Expect.Not, values, where),
        };
    }

    // A text with its placeholders filled in; null stays null.
    private static string? Filled(string? text, Dictionary<string, string> values, string where) =>
        text is null ? null : PlanPlaceholders.Fill(text, values, where);

    // The target of an open: a target of the plan, maybe with a query, or a site-relative path
    // that starts with one '/'. An absolute URL is refused.
    private static void CheckOpen(PlanStep step, List<string> targets)
    {
        string addr = step.Addr!;
        int cut = addr.IndexOfAny(['?', '#']);
        string head = cut < 0 ? addr : addr[..cut];
        bool target = targets.Contains(head, StringComparer.Ordinal);
        bool path = head.StartsWith('/') && IsRelative(head);
        bool safe = (target || path) && !addr.Contains("://", StringComparison.Ordinal)
            && !addr.Contains('\\', StringComparison.Ordinal);
        if (safe)
        {
            return;
        }

        throw new PlanRefusedException(
            "step " + step.Id + ": open takes a target of the plan or a site-relative path, never an absolute URL");
    }

    // A tab step once its placeholders are filled in: a switch names a tab (t<n>), a close names
    // a tab, and a new tab opens what an open of the plan may open (a target of the plan or a
    // site-relative path, never an absolute URL). The words are not echoed.
    private static void CheckTab(PlanStep step, List<string> targets)
    {
        string[] words = step.Addr is null ? [step.Value ?? string.Empty] : [step.Value ?? string.Empty, step.Addr];
        if (!TabWords.Fit(words))
        {
            throw new PlanRefusedException("step " + step.Id + ": " + TabWords.Refused);
        }

        if (step.Value is not TabWords.New)
        {
            return;
        }

        CheckOpen(step, targets);
    }

    // The words of a step through the parser of the command line, as do checks them.
    private static void Words(PlanStep step, IPlanParser parser)
    {
        string[] words = step.Words();

        // The parser of the command line reads a word that starts with '@' as a response file: a
        // plan never makes the executable read a file.
        if (words.Skip(1).Any(word => word.StartsWith('@')))
        {
            throw new PlanRefusedException("step " + step.Id + ": a field may not start with '@'");
        }

        if (parser.Check(words, out IReadOnlyList<string> args) is { } refusal)
        {
            throw new PlanRefusedException("step " + step.Id + ": " + refusal);
        }

        step.Args = [.. args];
    }

    // Tells whether the id of a plan (or of a check) matches [a-z0-9-]{1,48}.
    internal static bool IsPlanId(string id)
    {
        foreach (char character in id)
        {
            if (!char.IsAsciiLetterLower(character) && !char.IsAsciiDigit(character) && character is not '-')
            {
                return false;
            }
        }

        return id.Length is > 0 and <= PlanContract.MaxIdChars;
    }

    // Tells whether the text is a relative name or path: no scheme, no authority, no backslash.
    private static bool IsRelative(string text)
    {
        return !text.Contains(':', StringComparison.Ordinal)
            && !text.StartsWith("//", StringComparison.Ordinal)
            && !text.Contains('\\', StringComparison.Ordinal);
    }

    // Tells whether the text holds printable ASCII alone, no space.
    internal static bool IsPrintableAscii(string? text)
    {
        if (text is null)
        {
            return false;
        }

        foreach (char character in text)
        {
            if (character is < '!' or > '~')
            {
                return false;
            }
        }

        return true;
    }
}
