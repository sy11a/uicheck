using System.Globalization;
using System.Text.Json;

namespace Uicheck.Core.Browser;

/// <summary>
/// The value at a path in a JSON: the path is dotted and holds the indexes of the arrays
/// (decision 0002 B7). The body of a response is read only when a path is asked for.
/// </summary>
public static class JsonPath
{
    /// <summary>
    /// What a path in a JSON holds.
    /// </summary>
    public enum Kind
    {
        /// <summary>
        /// The path holds a value.
        /// </summary>
        Value,

        /// <summary>
        /// The path holds nothing: the JSON is there, the value is not.
        /// </summary>
        Missing,

        /// <summary>
        /// The body was not JSON at all.
        /// </summary>
        NotJson,
    }

    /// <summary>
    /// The value at a path in a JSON.
    /// </summary>
    /// <param name="Kind">What the path holds.</param>
    /// <param name="IsString">The value is a string.</param>
    /// <param name="IsScalar">The value is a string, a number, a boolean or null.</param>
    /// <param name="Text">The value as text; null when the path holds nothing.</param>
    public sealed record Value(Kind Kind, bool IsString, bool IsScalar, string? Text);

    /// <summary>
    /// Reads the value at the path in the JSON text.
    /// </summary>
    /// <param name="text">The text of the JSON.</param>
    /// <param name="path">The dotted path of the value: <c>a.b[0].c</c>.</param>
    /// <returns>The value at the path.</returns>
    public static Value Read(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            // The body is not JSON: the caller says so and shows nothing of it.
            return new Value(Kind.NotJson, IsString: false, IsScalar: false, Text: null);
        }

        using (document)
        {
            JsonElement element = document.RootElement;
            foreach (Step step in Steps(path))
            {
                if (!Walk(element, step, out element))
                {
                    return new Value(Kind.Missing, IsString: false, IsScalar: false, Text: null);
                }
            }

            bool isString = element.ValueKind is JsonValueKind.String;
            bool isScalar = element.ValueKind is JsonValueKind.String
                or JsonValueKind.Number
                or JsonValueKind.True
                or JsonValueKind.False
                or JsonValueKind.Null;
            return new Value(Kind.Value, isString, isScalar, Text(element, isString));
        }
    }

    // The text of the value: a string is its own text, the rest is the JSON of it.
    private static string Text(JsonElement element, bool isString) =>
        isString ? element.GetString() ?? string.Empty : element.GetRawText();

    // The steps of the path: the names of the objects and the indexes of the arrays.
    private static List<Step> Steps(string path)
    {
        List<Step> steps = [];
        foreach (string part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            int bracket = part.IndexOf('[', StringComparison.Ordinal);
            if (bracket < 0)
            {
                steps.Add(new Step(StepKind.Name, part, 0));
                continue;
            }

            steps.Add(new Step(StepKind.Name, part[..bracket], 0));
            foreach (int index in Indexes(part[bracket..]))
            {
                steps.Add(new Step(StepKind.Index, string.Empty, index));
            }
        }

        return steps;
    }

    // The indexes of the arrays of one part of the path: the numbers between the
    // brackets. A number that is not a number is no index at all.
    private static List<int> Indexes(string rest)
    {
        List<int> indexes = [];
        int at = 0;
        while (at < rest.Length)
        {
            int open = rest.IndexOf('[', at);
            int close = rest.IndexOf(']', at);
            if (open < 0 || close < open)
            {
                break;
            }

            if (int.TryParse(
                rest.AsSpan(open + 1, close - open - 1),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int index))
            {
                indexes.Add(index);
            }

            at = close + 1;
        }

        return indexes;
    }

    // One step of the path: the name of an object or the index of an array.
    private static bool Walk(JsonElement element, Step step, out JsonElement next)
    {
        next = default;
        if (step.Kind is StepKind.Name)
        {
            return element.ValueKind is JsonValueKind.Object
                && element.TryGetProperty(step.Name, out next);
        }

        if (element.ValueKind is not JsonValueKind.Array)
        {
            return false;
        }

        int index = 0;
        foreach (JsonElement item in element.EnumerateArray())
        {
            if (index == step.Index)
            {
                next = item;
                return true;
            }

            index++;
        }

        return false;
    }

    // The kind of a step of the path.
    private enum StepKind
    {
        /// <summary>
        /// The name of a property of an object.
        /// </summary>
        Name,

        /// <summary>
        /// The index of an item of an array.
        /// </summary>
        Index,
    }

    // One step of the path.
    private readonly record struct Step(StepKind Kind, string Name, int Index);
}
