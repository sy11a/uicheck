using System.Security.Cryptography;
using System.Text;

namespace Uicheck.Core.Plan;

// The placeholders of a plan (section 2): {name} only from data, plus the built-ins {nonce} and
// {run}. A value matches [A-Za-z0-9 _.,:/-]{1,64} after substitution. Page text never fills a
// placeholder: nothing a step answers reaches this class.
internal static class PlanPlaceholders
{
    // The characters of a nonce.
    private const string NonceAlphabet = "abcdefghijklmnopqrstuvwxyz0123456789";

    // A new nonce of 6 characters [a-z0-9], from the random numbers of the system.
    internal static string NewNonce() =>
        new(RandomNumberGenerator.GetItems<char>(NonceAlphabet, PlanContract.NonceChars));

    // The values of the placeholders: the data with its own {nonce} and {run} filled in, and the
    // built-ins. A data value may name only the built-ins.
    internal static Dictionary<string, string> Values(
        IReadOnlyDictionary<string, string> data, string nonce, string run)
    {
        Dictionary<string, string> builtIns = new(StringComparer.Ordinal) { ["nonce"] = nonce, ["run"] = run };
        Dictionary<string, string> values = new(builtIns, StringComparer.Ordinal);
        foreach ((string key, string template) in data)
        {
            string value = Fill(template, builtIns, "data " + key);
            if (!IsValue(value))
            {
                throw new PlanRefusedException("data " + key + ": a value takes 1-64 of [A-Za-z0-9 _.,:/-]");
            }

            values[key] = value;
        }

        return values;
    }

    // The text with every {name} replaced by its value; an unknown or a malformed placeholder
    // refuses the plan.
    internal static string Fill(string text, IReadOnlyDictionary<string, string> values, string where)
    {
        if (!text.Contains('{', StringComparison.Ordinal) && !text.Contains('}', StringComparison.Ordinal))
        {
            return text;
        }

        StringBuilder filled = new(text.Length);
        int index = 0;
        while (index < text.Length)
        {
            char character = text[index];
            if (character is '}')
            {
                throw new PlanRefusedException(where + ": a '}' without its '{'");
            }

            if (character is not '{')
            {
                filled.Append(character);
                index++;
                continue;
            }

            int end = text.IndexOf('}', index + 1);
            string name = end < 0 ? string.Empty : text[(index + 1)..end];
            if (end < 0 || !IsName(name))
            {
                throw new PlanRefusedException(where + ": a bad placeholder");
            }

            if (!values.TryGetValue(name, out string? value))
            {
                throw new PlanRefusedException(where + ": unknown placeholder {" + name + "}");
            }

            filled.Append(value);
            index = end + 1;
        }

        return filled.ToString();
    }

    // Tells whether the text is the name of a placeholder or a data key: [A-Za-z_][A-Za-z0-9_]{0,31}.
    internal static bool IsName(string name)
    {
        if (name.Length is 0 || name.Length > PlanContract.MaxDataKeyChars
            || !(char.IsAsciiLetter(name[0]) || name[0] is '_'))
        {
            return false;
        }

        foreach (char character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '_')
            {
                return false;
            }
        }

        return true;
    }

    // Tells whether the data key looks like a secret (section 7).
    internal static bool IsSecretLike(string key)
    {
        string lower = key.ToLowerInvariant();
        foreach (string part in PlanContract.SecretParts)
        {
            if (lower.Contains(part, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // Tells whether the value matches [A-Za-z0-9 _.,:/-]{1,64}.
    private static bool IsValue(string value)
    {
        if (value.Length is 0 or > PlanContract.MaxValueChars)
        {
            return false;
        }

        foreach (char character in value)
        {
            if (!(char.IsAsciiLetterOrDigit(character) || character is ' ' or '_' or '.' or ',' or ':' or '/' or '-'))
            {
                return false;
            }
        }

        return true;
    }
}
