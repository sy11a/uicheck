using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

/// <summary>
/// The strict reading of a check file <c>uicheck-check/1</c> (docs/cases/0003-feedback-loop,
/// section 2.2): an unknown key, a duplicate key, a wrong type, a text over its cap or a file over
/// 64 KB refuses the whole check, before anything runs. The plan inside is a whole
/// <c>uicheck-plan/1</c> object, compiled by the plan compiler for the session of the first
/// attempt; its steps may hold <c>premise</c> and <c>effect</c>. Then the validator.
/// </summary>
public static class CheckJson
{
    // The keys of a check, of a premise, of a verify route and of the limits.
    private static readonly string[] _checkKeys =
        ["contract", "id", "claim", "build", "premises", "plan", "verify", "limits", "before", "rerun", "evidence"];

    private static readonly string[] _premiseKeys = ["id", "text", "basis", "src"];
    private static readonly string[] _evidenceKeys = ["id", "after", "addr"];
    private static readonly string[] _routeKeys = ["for", "kind", "steps"];
    private static readonly string[] _limitKeys = ["attempts", "backoff_s"];

    /// <summary>
    /// Reads and validates the bytes of a check file.
    /// </summary>
    /// <param name="bytes">The bytes of the check file, read once.</param>
    /// <param name="site">The site the command line names, or null for the plan's own.</param>
    /// <param name="now">The time the check starts, in UTC.</param>
    /// <param name="parser">The parser of the command line, through which every plan step's words pass.</param>
    /// <param name="nonce">The nonce of the first attempt; null for a new random one.</param>
    /// <param name="file">The full path of the check file, kept in the verdict for the lint of the report; null for none.</param>
    /// <returns>The compiled check, or the line of its refusal.</returns>
    public static CheckReadResult Read(
        ReadOnlyMemory<byte> bytes, string? site, DateTimeOffset now, IPlanParser parser, string? nonce = null, string? file = null)
    {
        ArgumentNullException.ThrowIfNull(parser);
        try
        {
            CompiledCheck check = Check(bytes, site, now, parser, nonce, file);
            CheckValidator.Validate(check);
            return CheckReadResult.Passed(check);
        }
        catch (PlanRefusedException refusal)
        {
            return CheckReadResult.Refused(refusal.Message);
        }
    }

    // The check read; a refusal throws.
    private static CompiledCheck Check(
        ReadOnlyMemory<byte> bytes, string? site, DateTimeOffset now, IPlanParser parser, string? nonce, string? file)
    {
        if (bytes.Length > CheckContract.MaxCheckBytes)
        {
            throw new PlanRefusedException("the check is over 64 KB");
        }

        using JsonDocument document = Parse(bytes);
        JsonElement root = document.RootElement;
        Contract(root);
        PlanJson.Keys(root, string.Empty, _checkKeys);
        string id = PlanJson.Text(root, "id", string.Empty, PlanContract.MaxIdChars, required: true)!;
        if (!PlanCompiler.IsPlanId(id) || !CheckContract.IsSessionable(id))
        {
            throw new PlanRefusedException("id takes 1-48 of [a-z0-9-]");
        }

        string claim = PlanJson.Text(root, "claim", string.Empty, CheckContract.MaxClaimChars, required: true)!;
        string? build = PlanJson.Text(root, "build", string.Empty, CheckContract.MaxBuildChars);
        List<CheckPremise> premises = Premises(root);
        (int attempts, int backoff) = Limits(root);
        bool beforeNone = Word(root, "before", "none");
        bool rerunSafe = Word(root, "rerun", "safe");
        CompiledPlan plan = Plan(root, id, site, now, parser, nonce);
        List<CheckRoute> routes = Routes(root);
        // A step that does not read is refused by the validator, with its own line.
        foreach (PlanStep step in routes.SelectMany(route => route.Steps).Where(step => step.IsRead))
        {
            PlanCompiler.BindRouteStep(step, plan, parser);
        }

        List<CheckEvidence> evidence = Evidence(root);
        foreach (CheckEvidence shot in evidence)
        {
            PlanCompiler.BindRouteStep(shot.Step, plan, parser);
        }

        return new CompiledCheck
        {
            Id = id,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes.Span)),
            Plan = plan,
            Claim = claim,
            Build = build,
            Premises = premises,
            Routes = routes,
            Evidence = evidence,
            File = file,
            Attempts = attempts,
            BackoffSeconds = backoff,
            BeforeNone = beforeNone,
            RerunSafe = rerunSafe,
        };
    }

    // The JSON of the check: strict, no comments, no trailing commas, a small depth (the plan's,
    // one level deeper). The refusal names the place of the error, never a character of the file.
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
            MaxDepth = PlanContract.MaxDepth + 1,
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

    // The contract of the check: this binary takes uicheck-check/1 alone.
    private static void Contract(JsonElement root)
    {
        if (root.ValueKind is not JsonValueKind.Object)
        {
            throw new PlanRefusedException("the check is not an object");
        }

        string? contract = root.TryGetProperty("contract", out JsonElement value) && value.ValueKind is JsonValueKind.String
            ? value.GetString()
            : null;
        if (string.Equals(contract, CheckContract.CheckContractName, StringComparison.Ordinal))
        {
            return;
        }

        string named = contract is { Length: <= 32 } && PlanCompiler.IsPrintableAscii(contract) ? contract : "(none)";
        throw new PlanRefusedException(
            "unsupported contract " + named + "; this uicheck takes " + CheckContract.CheckContractName);
    }

    // The premises of the check.
    private static List<CheckPremise> Premises(JsonElement root)
    {
        List<CheckPremise> premises = [];
        foreach (JsonElement item in PlanJson.Items(root, "premises", string.Empty, CheckContract.MaxPremises))
        {
            if (item.ValueKind is not JsonValueKind.Object)
            {
                throw new PlanRefusedException("a premise is not an object");
            }

            if (!item.TryGetProperty("id", out JsonElement value) || value.ValueKind is not JsonValueKind.String
                || !PlanJson.IsWord(value.GetString()!, CheckContract.MaxPremiseIdChars))
            {
                throw new PlanRefusedException("a premise needs an id of 1-32 letters, digits, '_', '-' or '.'");
            }

            string id = value.GetString()!;
            string where = "premise " + id;
            PlanJson.Keys(item, where, _premiseKeys);
            string text = PlanJson.Text(item, "text", where, CheckContract.MaxPremiseTextChars, required: true)!;
            string? basis = PlanJson.Text(item, "basis", where, 16, required: true);
            if (!CheckContract.Bases.Contains(basis, StringComparer.Ordinal))
            {
                throw new PlanRefusedException(where + ": basis takes code, data, observed or guess");
            }

            premises.Add(new CheckPremise(id, text, basis!, Src(item, where)));
        }

        return premises;
    }

    // The source of a premise: optional, and may be empty (a guess has none); at most 160
    // characters with no control character.
    private static string Src(JsonElement premise, string where)
    {
        if (!premise.TryGetProperty("src", out JsonElement value))
        {
            return string.Empty;
        }

        if (value.ValueKind is not JsonValueKind.String)
        {
            throw new PlanRefusedException(where + ": src is not a string");
        }

        string src = value.GetString()!;
        if (src.Length > CheckContract.MaxSrcChars)
        {
            throw new PlanRefusedException(
                where + string.Create(CultureInfo.InvariantCulture, $": src takes at most {CheckContract.MaxSrcChars} characters"));
        }

        return PlanJson.IsPlainText(src) ? src : throw new PlanRefusedException(where + ": src holds a control character");
    }

    // The limits of the check, with their defaults.
    private static (int Attempts, int Backoff) Limits(JsonElement root)
    {
        if (!root.TryGetProperty("limits", out JsonElement limits))
        {
            return (CheckContract.DefaultAttempts, CheckContract.DefaultBackoffSeconds);
        }

        PlanJson.Keys(limits, "limits", _limitKeys);
        return (
            PlanJson.Whole(limits, "attempts", "limits", CheckContract.MinAttempts, CheckContract.MaxAttempts)
                ?? CheckContract.DefaultAttempts,
            PlanJson.Whole(limits, "backoff_s", "limits", CheckContract.MinBackoffSeconds, CheckContract.MaxBackoffSeconds)
                ?? CheckContract.DefaultBackoffSeconds);
    }

    // A key that takes one word alone: true when it is there.
    private static bool Word(JsonElement root, string key, string word)
    {
        string? value = PlanJson.Text(root, key, string.Empty, 16);
        if (value is null)
        {
            return false;
        }

        if (string.Equals(value, word, StringComparison.Ordinal))
        {
            return true;
        }

        throw new PlanRefusedException(key + " takes " + word);
    }

    // The plan of the check: a whole uicheck-plan/1 object, compiled by the plan compiler for the
    // session of the first attempt, its steps allowed premise and effect.
    private static CompiledPlan Plan(
        JsonElement root, string id, string? site, DateTimeOffset now, IPlanParser parser, string? nonce)
    {
        if (!root.TryGetProperty("plan", out JsonElement plan))
        {
            throw new PlanRefusedException("plan is missing");
        }

        if (plan.ValueKind is not JsonValueKind.Object)
        {
            throw new PlanRefusedException("plan is not an object");
        }

        PlanCompileOptions options = new()
        {
            Site = site,
            Now = now,
            Nonce = nonce,
            Session = CheckContract.Session(id, 1),
            CheckSteps = true,
        };
        PlanCompileResult compiled = PlanCompiler.Compile(Encoding.UTF8.GetBytes(plan.GetRawText()), options, parser);
        return compiled.Plan ?? throw new PlanRefusedException("plan: " + compiled.Reason);
    }

    // The verify routes of the check: their steps read by the reader of a plan step, with no
    // premise and no effect, then bound with the placeholders of the plan (S7 runs them).
    private static List<CheckRoute> Routes(JsonElement root)
    {
        List<CheckRoute> routes = [];
        List<JsonElement> items = PlanJson.Items(root, "verify", string.Empty, CheckContract.MaxRoutes);
        for (int index = 0; index < items.Count; index++)
        {
            string where = "verify " + (index + 1).ToString(CultureInfo.InvariantCulture);
            JsonElement item = items[index];
            PlanJson.Keys(item, where, _routeKeys);
            string target = PlanJson.Text(item, "for", where, PlanContract.MaxStepIdChars, required: true)!;
            if (!PlanJson.IsWord(target, PlanContract.MaxStepIdChars))
            {
                throw new PlanRefusedException(where + ": for takes the id of a step");
            }

            string? kind = PlanJson.Text(item, "kind", where, 16, required: true);
            if (!CheckContract.RouteKinds.Contains(kind, StringComparer.Ordinal))
            {
                throw new PlanRefusedException(where + ": kind takes net, field or reopen");
            }

            if (!item.TryGetProperty("steps", out _))
            {
                throw new PlanRefusedException(where + ": steps is missing");
            }

            List<JsonElement> steps = PlanJson.Items(item, "steps", where, CheckContract.MaxRouteSteps);
            if (steps.Count is 0)
            {
                throw new PlanRefusedException(where + ": steps is empty");
            }

            routes.Add(new CheckRoute(target, kind!, [.. steps.Select(step => RouteStep(step, where))]));
        }

        return routes;
    }

    // The evidence shots of the check (section 2.9): at most 8, each exactly id, after and addr.
    // The id names a file: letters, digits, '_' and '-' alone. The shot is a plan step of the
    // evidence phase (never judged as a main step, never a write).
    private static List<CheckEvidence> Evidence(JsonElement root)
    {
        List<CheckEvidence> shots = [];
        List<JsonElement> items = PlanJson.Items(root, "evidence", string.Empty, CheckContract.MaxEvidence);
        for (int index = 0; index < items.Count; index++)
        {
            string where = "evidence " + (index + 1).ToString(CultureInfo.InvariantCulture);
            JsonElement item = items[index];
            PlanJson.Keys(item, where, _evidenceKeys);
            string id = PlanJson.Text(item, "id", where, PlanContract.MaxStepIdChars, required: true)!;
            if (!PlanJson.IsWord(id, PlanContract.MaxStepIdChars) || id.Contains('.', StringComparison.Ordinal))
            {
                throw new PlanRefusedException(where + ": id takes 1-32 letters, digits, '_' or '-'");
            }

            string after = PlanJson.Text(item, "after", where, PlanContract.MaxStepIdChars, required: true)!;
            if (!PlanJson.IsWord(after, PlanContract.MaxStepIdChars))
            {
                throw new PlanRefusedException(where + ": after takes the id of a main step or end");
            }

            string addr = PlanJson.Text(item, "addr", where, PlanContract.MaxFieldChars, required: true)!;
            PlanStep step = new() { Id = id, Phase = PlanPhase.Evidence, Command = "shot", Addr = addr };
            shots.Add(new CheckEvidence(id, after, addr, step));
        }

        return shots;
    }

    // One step of a verify route, read as a step of a plan; a refusal names the route.
    private static PlanStep RouteStep(JsonElement step, string where)
    {
        try
        {
            return PlanStepReader.Read(step, PlanPhase.Steps);
        }
        catch (PlanRefusedException refusal)
        {
            throw new PlanRefusedException(where + ": " + refusal.Message, refusal);
        }
    }
}
