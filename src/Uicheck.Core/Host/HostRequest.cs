using System.Text.Json.Serialization;

namespace Uicheck.Core.Host;

// The request of a client: the name of the command, its arguments and the session.
internal sealed record HostRequest(
    [property: JsonPropertyName("args")] string[] Args,
    [property: JsonPropertyName("session")] string Session);
