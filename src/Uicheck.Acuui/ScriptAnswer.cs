using System.Text.Json;

namespace Uicheck.Acuui;

// The answer of a script of the layer that is a list.
internal static class ScriptAnswer
{
    // The items of the answer, at most max of them, in their order; none when the page did
    // not answer or the answer is no list. The items live as long as the document.
    internal static IEnumerable<JsonElement> Items(JsonDocument? document, int max) =>
        document?.RootElement is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().Take(max) : [];
}
