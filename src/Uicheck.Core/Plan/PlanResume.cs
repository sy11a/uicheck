using System.Text.Json;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

/// <summary>
/// The previous run of a plan, for a resume with <c>--from</c>: the latest result file of the plan
/// under <c>&lt;state&gt;/plans/results</c>. A resume reuses its nonce, so the values a step set with
/// <c>{nonce}</c> before the resume still match; it is taken only when the previous run ran the very
/// same plan bytes (the same planSha256).
/// </summary>
public static class PlanResume
{
    /// <summary>
    /// The line of a resume that has no previous run of the same plan.
    /// </summary>
    public const string NoPreviousRun = "plan refused: --from needs the previous run of this plan";

    /// <summary>
    /// The run id of the latest run of the plan, when that run ran the same plan bytes.
    /// </summary>
    /// <param name="stateDirectory">The state directory of the site, already checked by its guard.</param>
    /// <param name="planId">The id of the plan.</param>
    /// <param name="planSha256">The SHA-256 of the plan file that runs now.</param>
    /// <returns>The run id of the previous run, or null when there is none or it ran other bytes.</returns>
    public static string? PreviousRun(string stateDirectory, string planId, string planSha256)
    {
        ArgumentNullException.ThrowIfNull(stateDirectory);
        ArgumentNullException.ThrowIfNull(planId);
        ArgumentNullException.ThrowIfNull(planSha256);

        string directory = Path.Combine(stateDirectory, "plans", "results");
        if (!System.IO.Directory.Exists(directory) || ParkFile.IsLink(directory))
        {
            return null;
        }

        (string Run, string Sha)? latest = null;
        foreach (string file in System.IO.Directory.EnumerateFiles(directory, planId + "-*.json"))
        {
            if (Read(file, planId) is { } entry
                && (latest is null || string.CompareOrdinal(entry.Run, latest.Value.Run) > 0))
            {
                latest = entry;
            }
        }

        return latest is { } found && string.Equals(found.Sha, planSha256, StringComparison.Ordinal)
            ? found.Run
            : null;
    }

    /// <summary>
    /// The nonce of a run id <c>r-yyyyMMdd-HHmmssfff-&lt;nonce&gt;</c>.
    /// </summary>
    /// <param name="runId">The run id.</param>
    /// <returns>The nonce, or null when the run id has none of 6 characters [a-z0-9].</returns>
    public static string? Nonce(string runId)
    {
        ArgumentNullException.ThrowIfNull(runId);
        int dash = runId.LastIndexOf('-');
        string nonce = dash < 0 ? string.Empty : runId[(dash + 1)..];
        bool valid = nonce.Length == PlanContract.NonceChars
            && nonce.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character));
        return valid ? nonce : null;
    }

    // The run id and the planSha256 of one result file of the plan; null when the file is no
    // result of this plan, is a link, is over the cap or does not read.
    private static (string Run, string Sha)? Read(string file, string planId)
    {
        try
        {
            FileInfo info = new(file);
            if (ParkFile.IsLink(file) || info.Length > PlanContract.MaxResultBytes)
            {
                return null;
            }

            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file));
            JsonElement root = document.RootElement;
            string? plan = Text(root, "plan");
            string? run = Text(root, "run");
            string? sha = Text(root, "planSha256");
            bool ours = string.Equals(plan, planId, StringComparison.Ordinal)
                && string.Equals(Text(root, "contract"), PlanContract.ResultContractName, StringComparison.Ordinal);
            return ours && IsRunId(run) && sha is not null ? (run!, sha) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // Tells whether the text is a run id of this binary, whole: r-<8 digits>-<9 digits>-<6 of [a-z0-9]>.
    internal static bool IsRunId(string? run)
    {
        if (run is not { Length: 27 } || !run.StartsWith("r-", StringComparison.Ordinal)
            || run[10] is not '-' || run[20] is not '-')
        {
            return false;
        }

        bool digits = !run.AsSpan(2, 8).ContainsAnyExceptInRange('0', '9')
            && !run.AsSpan(11, 9).ContainsAnyExceptInRange('0', '9');
        return digits && Nonce(run) is not null;
    }

    // A string of the object; null when it is not there or no string.
    private static string? Text(JsonElement root, string key)
    {
        return root.ValueKind is JsonValueKind.Object && root.TryGetProperty(key, out JsonElement value)
            && value.ValueKind is JsonValueKind.String
            ? value.GetString()
            : null;
    }
}
