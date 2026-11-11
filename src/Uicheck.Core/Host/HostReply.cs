using System.Text.Json.Serialization;

namespace Uicheck.Core.Host;

/// <summary>
/// The reply of the host: the line of the answer and its exit code (decision 0002 B2).
/// </summary>
/// <param name="Line">The answer, on one line.</param>
/// <param name="Code">The exit code of the command.</param>
public sealed record HostReply(
    [property: JsonPropertyName("line")] string Line,
    [property: JsonPropertyName("code")] int Code);
