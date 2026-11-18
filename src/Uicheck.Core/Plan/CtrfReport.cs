using System.Security.Cryptography;
using System.Text.Json;
using Uicheck.Core.Park;

namespace Uicheck.Core.Plan;

/// <summary>
/// The CTRF report of a run (section 3): one test per step of pre and steps, the statuses mapped
/// pass -&gt; passed, fail -&gt; failed, skipped -&gt; skipped, error -&gt; other. The file is the
/// user's alone; a link in its place is never written through.
/// </summary>
public static class CtrfReport
{
    // The version of the CTRF specification the report follows.
    private const string SpecVersion = "0.2.0";

    /// <summary>
    /// Writes the CTRF report of a run.
    /// </summary>
    /// <param name="path">The path the command line names.</param>
    /// <param name="result">The outcome of the run.</param>
    /// <param name="startedAt">The time the run started.</param>
    /// <returns>Null when the report was written; the reason it was not otherwise.</returns>
    public static string? Write(string path, PlanRunResult result, DateTimeOffset startedAt)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(result);
        // The report is made new for the user alone next to its path, then renamed over it: the
        // rename replaces whatever stands at the path (a link included) and never writes through it,
        // and the mode of an older file never carries over.
        string? temporary = null;
        try
        {
            string full = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(full) ?? throw new IOException("no directory");
            // 12 hex characters (48 bits) from the system's CSPRNG, as AskStore's names.
            temporary = Path.Combine(
                directory,
                "." + Path.GetFileName(full) + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)) + ".tmp");
            using (FileStream stream = new(temporary, ParkFile.CreateNewOptions()))
            {
                stream.Write(Bytes(result, startedAt));
            }

            File.Move(temporary, full, overwrite: true);
            temporary = null;
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return "ctrf not written: " + exception.GetType().Name;
        }
        finally
        {
            Remove(temporary);
        }
    }

    // Removes the temporary file of a report that was not renamed; quietly.
    private static void Remove(string? temporary)
    {
        if (temporary is null)
        {
            return;
        }

        try
        {
            File.Delete(temporary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The temporary file is the user's alone; a leftover is harmless.
        }
    }

    // The JSON of the report.
    internal static byte[] Bytes(PlanRunResult result, DateTimeOffset startedAt)
    {
        List<StepRecord> main = [.. result.Records.Where(record => record.IsMain)];
        long start = startedAt.ToUnixTimeMilliseconds();
        using MemoryStream memory = new();
        using (Utf8JsonWriter json = new(memory))
        {
            json.WriteStartObject();
            json.WriteString("reportFormat", "CTRF");
            json.WriteString("specVersion", SpecVersion);
            json.WriteStartObject("results");
            json.WriteStartObject("tool");
            json.WriteString("name", "uicheck");
            json.WriteEndObject();
            json.WriteStartObject("summary");
            json.WriteNumber("tests", main.Count);
            json.WriteNumber("passed", result.Count(StepStatus.Pass));
            json.WriteNumber("failed", result.Count(StepStatus.Fail));
            json.WriteNumber("pending", 0);
            json.WriteNumber("skipped", result.Count(StepStatus.Skipped));
            json.WriteNumber("other", result.Count(StepStatus.Error));
            json.WriteNumber("start", start);
            json.WriteNumber("stop", start + result.Ms);
            json.WriteEndObject();
            Tests(json, main, result.Plan.Id);
            json.WriteStartObject("extra");
            json.WriteString("plan", result.Plan.Id);
            json.WriteString("run", result.Plan.RunId);
            json.WriteString("planSha256", result.Plan.Sha256);
            json.WriteNumber("exit", result.Exit);
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return memory.ToArray();
    }

    // The tests of the report: one per step of pre and steps.
    private static void Tests(Utf8JsonWriter json, List<StepRecord> main, string plan)
    {
        json.WriteStartArray("tests");
        foreach (StepRecord record in main)
        {
            json.WriteStartObject();
            json.WriteString("name", record.Step.Id + " " + record.Step.Command);
            json.WriteString("status", Status(record.Status));
            json.WriteNumber("duration", record.Ms);
            if (record.Why is { } why)
            {
                json.WriteString("message", why);
            }

            json.WriteString("suite", "plan " + plan);
            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    // The CTRF status of a step status.
    private static string Status(StepStatus status)
    {
        return status switch
        {
            StepStatus.Pass => "passed",
            StepStatus.Fail => "failed",
            StepStatus.Skipped => "skipped",
            _ => "other",
        };
    }
}
