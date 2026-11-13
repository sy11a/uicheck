using System.Text;
using System.Text.Json;

namespace Uicheck.Core.Park;

// One line of a journal, read strictly: valid UTF-8, one JSON object and nothing around it,
// every field the host writes present once with its exact type, and no other field.
internal static class JournalLine
{
    // The fields of a line, in the order the host writes them.
    private static readonly string[] _fields = ["t", "cmd", "args", "addr", "locator", "answer", "code", "mark"];

    // The options of the JSON of a line: no comment, no trailing comma, a flat object.
    private static readonly JsonDocumentOptions _options = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 4,
    };

    // The strict UTF-8 of a line: an invalid byte is an error, never a replacement.
    private static readonly UTF8Encoding _strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // The step of a line: null when the line is not a line of the journal.
    internal static ParkStep? Parse(ReadOnlyMemory<byte> line, int number)
    {
        ReadOnlySpan<byte> span = line.Span;

        // The host writes the object and nothing around it: no mark of the byte order, no
        // space and no carriage return.
        if (span.Length < 2 || span[0] is not (byte)'{' || span[^1] is not (byte)'}')
        {
            return null;
        }

        try
        {
            _ = _strict.GetCharCount(span);
            using JsonDocument document = JsonDocument.Parse(line, _options);
            return Step(document.RootElement, number);
        }
        catch (Exception exception) when (
            exception is DecoderFallbackException or JsonException or InvalidOperationException)
        {
            // Not UTF-8, not JSON, or a text that is no text of UTF-16.
            return null;
        }
    }

    // The step of the object of a line.
    private static ParkStep? Step(JsonElement root, int number)
    {
        if (root.ValueKind is not JsonValueKind.Object)
        {
            return null;
        }

        JsonElement[] values = new JsonElement[_fields.Length];
        bool[] seen = new bool[_fields.Length];
        foreach (JsonProperty property in root.EnumerateObject())
        {
            int index = Array.IndexOf(_fields, property.Name);
            if (index < 0 || seen[index])
            {
                // A field the host does not write, or a field written twice.
                return null;
            }

            seen[index] = true;
            values[index] = property.Value;
        }

        return Array.TrueForAll(seen, field => field) ? Build(values, number) : null;
    }

    // The step out of the values of the fields, each of its exact type.
    private static ParkStep? Build(JsonElement[] values, int number)
    {
        string? time = Text(values[0]);
        string? command = Text(values[1]);
        string[]? args = Texts(values[2]);
        string? answer = Text(values[5]);
        int? code = Number(values[6]);
        int? mark = Number(values[7]);
        bool optionals = IsTextOrNull(values[3]) && IsTextOrNull(values[4]);
        if (time is null || command is null || args is null || answer is null ||
            code is null || mark is null || !optionals)
        {
            return null;
        }

        return new ParkStep(number, command, args, Text(values[3]), Text(values[4]), answer, code.Value, mark.Value);
    }

    // The text of a value: null when the value is no text.
    private static string? Text(JsonElement value) =>
        value.ValueKind is JsonValueKind.String ? value.GetString() : null;

    // Tells whether the value is a text or null.
    private static bool IsTextOrNull(JsonElement value) =>
        value.ValueKind is JsonValueKind.String or JsonValueKind.Null;

    // The whole number of a value: null when the value is no whole number of 32 bits.
    private static int? Number(JsonElement value) =>
        value.ValueKind is JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;

    // The texts of an array: null when the value is no array of texts.
    private static string[]? Texts(JsonElement value)
    {
        if (value.ValueKind is not JsonValueKind.Array)
        {
            return null;
        }

        List<string> texts = [];
        foreach (JsonElement item in value.EnumerateArray())
        {
            string? text = Text(item);
            if (text is null)
            {
                return null;
            }

            texts.Add(text);
        }

        return [.. texts];
    }
}
