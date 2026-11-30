using System.Globalization;
using System.Text.Json;

namespace Uicheck.Core.Plan;

// The strict reading of the JSON of a plan: an object holds only the keys it may hold, each
// at most once, each of its type. Any other shape refuses the whole plan.
internal static class PlanJson
{
    // Checks that the element is an object whose keys are all allowed and none twice.
    internal static void Keys(JsonElement element, string where, params string[] allowed)
    {
        if (element.ValueKind is not JsonValueKind.Object)
        {
            throw new PlanRefusedException(where + " is not an object");
        }

        HashSet<string> seen = [with(StringComparer.Ordinal)];
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new PlanRefusedException(Where(where) + "unknown key " + Name(property.Name));
            }

            if (!seen.Add(property.Name))
            {
                throw new PlanRefusedException(Where(where) + "duplicate key " + Name(property.Name));
            }
        }
    }

    // A string of the object: null when the key is not there; refused when it is of another
    // type, empty, too long, or holds a control or format character.
    internal static string? Text(JsonElement element, string key, string where, int max, bool required = false)
    {
        if (!element.TryGetProperty(key, out JsonElement value))
        {
            return required ? throw new PlanRefusedException(Where(where) + key + " is missing") : null;
        }

        if (value.ValueKind is not JsonValueKind.String)
        {
            throw new PlanRefusedException(Where(where) + key + " is not a string");
        }

        string text = value.GetString()!;
        if (text.Length is 0 || text.Length > max)
        {
            throw new PlanRefusedException(
                Where(where) + key + string.Create(CultureInfo.InvariantCulture, $" takes 1 to {max} characters"));
        }

        if (!IsPlainText(text))
        {
            throw new PlanRefusedException(Where(where) + key + " holds a control character");
        }

        return text;
    }

    // A whole number of the object in its range: null when the key is not there.
    internal static int? Whole(JsonElement element, string key, string where, int min, int max)
    {
        if (!element.TryGetProperty(key, out JsonElement value))
        {
            return null;
        }

        if (value.ValueKind is not JsonValueKind.Number || !value.TryGetInt32(out int number)
            || number < min || number > max)
        {
            throw new PlanRefusedException(
                Where(where) + key + string.Create(CultureInfo.InvariantCulture, $" takes a whole number {min}-{max}"));
        }

        return number;
    }

    // A number of the object: null when the key is not there.
    internal static decimal? Number(JsonElement element, string key, string where)
    {
        if (!element.TryGetProperty(key, out JsonElement value))
        {
            return null;
        }

        if (value.ValueKind is not JsonValueKind.Number || !value.TryGetDecimal(out decimal number))
        {
            throw new PlanRefusedException(Where(where) + key + " is not a number");
        }

        return number;
    }

    // A boolean of the object: false when the key is not there.
    internal static bool Flag(JsonElement element, string key, string where)
    {
        if (!element.TryGetProperty(key, out JsonElement value))
        {
            return false;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new PlanRefusedException(Where(where) + key + " is not true or false"),
        };
    }

    // An array of the object: empty when the key is not there.
    internal static List<JsonElement> Items(JsonElement element, string key, string where, int max)
    {
        if (!element.TryGetProperty(key, out JsonElement value))
        {
            return [];
        }

        if (value.ValueKind is not JsonValueKind.Array)
        {
            throw new PlanRefusedException(Where(where) + key + " is not an array");
        }

        List<JsonElement> items = [.. value.EnumerateArray()];
        if (items.Count > max)
        {
            throw new PlanRefusedException(
                Where(where) + key + string.Create(CultureInfo.InvariantCulture, $" takes at most {max} items"));
        }

        return items;
    }

    // Tells whether the text holds no control, format, separator-of-lines or lone surrogate
    // character: a field of a plan never breaks a line or hides text.
    internal static bool IsPlainText(string text)
    {
        foreach (char character in text)
        {
            UnicodeCategory category = char.GetUnicodeCategory(character);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)
            {
                return false;
            }
        }

        return true;
    }

    // Tells whether the text is a safe word: ASCII letters, digits, '_', '-' and '.' only.
    internal static bool IsWord(string text, int max)
    {
        if (text.Length is 0 || text.Length > max)
        {
            return false;
        }

        foreach (char character in text)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    // The name of a key as a refusal may show it: the key itself only when it is a safe word.
    internal static string Name(string key) => IsWord(key, 32) ? key : "(not shown)";

    // The place of a refusal: the step or the part of the plan, then a colon.
    private static string Where(string where) => where.Length is 0 ? string.Empty : where + ": ";
}
