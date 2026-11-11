using System.Text.Json.Serialization;

namespace Uicheck.Core.Host;

// The request of a client: the name of the command, its arguments and the session
// (decision 0002 B1, B14).
internal sealed record HostRequest(
    [property: JsonPropertyName("args")] string[] Args,
    [property: JsonPropertyName("session")] string Session);
