using System.Text.Json;
using Uicheck.Core.Check;

namespace Uicheck.Core.Tests.Check;

// One run of a check (CheckRunKit.RunAsync): the compiled check, its outcome and its verdict file.
internal sealed class CheckRan(CompiledCheck check, CheckOutcome outcome, JsonDocument verdict) : IDisposable
{
    public CompiledCheck Check => check;

    public int Exit => outcome.Exit;

    public IReadOnlyList<string> Lines => outcome.Lines;

    public string First => outcome.Lines[0];

    public LineParts Line => CheckRunKit.Parse(outcome.Lines[0]);

    public string VerdictPath => outcome.VerdictPath!;

    public string VerdictName => Path.GetFileName(VerdictPath);

    public JsonElement Root => verdict.RootElement;

    // The verdict, the reason and the next word of the verdict file.
    public (string Verdict, string? Reason, string Next) Words =>
        (Root.GetProperty("verdict").GetString()!, Root.GetProperty("reason").GetString(), Root.GetProperty("next").GetString()!);

    public JsonElement[] Routes => [.. Root.GetProperty("routes").EnumerateArray()];

    public string[] Flags => [.. Root.GetProperty("flags").EnumerateArray().Select(flag => flag.GetString()!)];

    public string[] Triage => [.. Root.GetProperty("triage").EnumerateArray().Select(step => step.GetString()!)];

    public void Dispose() => verdict.Dispose();
}
