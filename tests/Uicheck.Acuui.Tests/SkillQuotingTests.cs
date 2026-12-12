using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Uicheck.Core.Skill;
using Xunit;

namespace Uicheck.Acuui.Tests;

// The shell globs or splits an argument with a space or [ ] * ? & ; unless it is quoted, so the skill says
// to single-quote such an argument and every example does. The code spans of SKILL.md and SKILL.acuui.md are scanned:
// a span that starts with a command, or an address of the core (role:, css:, testid:), is an example. An optional part
// of a syntax line ("[--depth n]", "[json path]": a bracket after a space with no quote inside) and a placeholder
// ("<json path>") are notation, not arguments.
public sealed partial class SkillQuotingTests
{
    private static readonly SearchValues<char> _special = SearchValues.Create("[]*?&;");

    // The most arguments a command takes: one more in an example means an argument with a space that is not quoted.
    private static readonly Dictionary<string, int> _arity = new(StringComparer.Ordinal)
    {
        ["open"] = 1,
        ["get"] = 1,
        ["set"] = 2,
        ["act"] = 1,
        ["find"] = 1,
        ["shot"] = 1,
        ["map"] = 1,
        ["net"] = 2,
    };

    private static readonly string[] _commands =
        ["open", "get", "set", "act", "mark", "errors", "net", "find", "tree", "cache", "shot", "diff-shot", "do", "more", "stop", "park", "run", "map", "uicheck"];

    private static readonly string[] _addressPrefixes = ["role:", "css:", "testid:"];

    [GeneratedRegex("`(?<span>[^`]+)`", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex CodeSpan { get; }

    [GeneratedRegex("""(?<=\s)\[[^\]'"]*\]""", RegexOptions.None, matchTimeoutMilliseconds: 10000)]
    private static partial Regex OptionalPart { get; }

    public static TheoryData<string, string> Examples()
    {
        TheoryData<string, string> data = [];
        foreach ((string file, string text) in new[] { ("SKILL.md", SkillFile.CoreText), ("SKILL.acuui.md", new AcuuiLayer().SkillSection) })
        {
            foreach (Match span in CodeSpan.Matches(text))
            {
                string example = span.Groups["span"].Value;
                if (IsExample(example))
                {
                    data.Add(file, example);
                }
            }
        }

        return data;
    }

    [Fact]
    public void CoreText_SaysToSingleQuoteAnArgumentWithASpaceOrAGlobCharacter() =>
        Assert.Contains("Single-quote any argument with a space or `[ ] * ? & ;`", SkillFile.CoreText, StringComparison.Ordinal);

    // The scan sees the examples it is meant for: a vacuous scan would pass anything.
    [Fact]
    public void Examples_HoldTheQuotedOnesOfBothFiles()
    {
        HashSet<string> spans = new(Examples().Select(row => row.Data.Item2), StringComparer.Ordinal);

        Assert.Contains("'role:button[name=\"Save\"]'", spans);
        Assert.Contains("net '*save*' status", spans);
        Assert.Contains("find '<text>'", spans);
        Assert.Contains("set View.Field 'lab check'", spans);
        Assert.Contains("'css:.a, .b'", spans);
        Assert.Contains("open --shell SO301000", spans);
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Example_EveryArgumentWithASpaceOrAGlobCharacter_IsQuoted(string file, string example)
    {
        List<(string Text, bool Quoted, string Bare)> tokens = Tokens(OptionalPart.Replace(example, string.Empty));

        foreach ((string text, _, string bare) in tokens)
        {
            Assert.False(
                bare.AsSpan().ContainsAny(_special),
                $"{file}: `{example}`: the argument {text} holds one of [ ] * ? & ; and is not quoted");
        }

        if (tokens.Count > 0 && _arity.TryGetValue(tokens[0].Text, out int most))
        {
            // An option (--shell) is not an argument: only the other tokens count toward the arity.
            int arguments = tokens.Skip(1).Count(token => !token.Text.StartsWith('-'));
            Assert.True(
                arguments <= most,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{file}: `{example}`: {arguments} arguments for {tokens[0].Text} (at most {most}): one has a space and is not quoted"));
        }

        if (!IsAddress(example))
        {
            return;
        }

        Assert.True(tokens.Count is 1, $"{file}: `{example}`: an address with a space is not quoted");
    }

    // A URL (& ?), a text (spaces) and a glob (* ?) are quoted where an example takes them.
    [Theory]
    [MemberData(nameof(Examples))]
    public void Example_AUrlTextOrGlobPlaceholder_IsQuoted(string file, string example)
    {
        foreach ((string text, bool quoted, _) in Tokens(OptionalPart.Replace(example, string.Empty)).Skip(1))
        {
            Assert.False(
                !quoted && text is "<url>" or "<text>" or "<glob>",
                $"{file}: `{example}`: {text} is not quoted");
        }
    }

    private static bool IsExample(string span)
    {
        string first = span.Split(' ', 2)[0];
        return _commands.Contains(first, StringComparer.Ordinal) || IsAddress(span);
    }

    private static bool IsAddress(string span)
    {
        string bare = span.TrimStart('\'');
        return _addressPrefixes.Any(prefix => bare.StartsWith(prefix, StringComparison.Ordinal));
    }

    // The words of a command line as a shell splits them: a quote (single or double) keeps its spaces and marks the word
    // quoted; a placeholder <...> keeps its spaces as notation. Bare is what of the word is outside any quote: the shell
    // globs it (role:button[name="Save"] is bare at its brackets).
    private static List<(string Text, bool Quoted, string Bare)> Tokens(string line)
    {
        List<(string, bool, string)> tokens = [];
        StringBuilder word = new();
        StringBuilder bare = new();
        bool quoted = false;
        bool any = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (char.IsWhiteSpace(c))
            {
                if (any)
                {
                    tokens.Add((word.ToString(), quoted, bare.ToString()));
                }

                word.Clear();
                bare.Clear();
                quoted = false;
                any = false;
                continue;
            }

            any = true;
            char close = c switch
            {
                '\'' => '\'',
                '"' => '"',
                '<' => '>',
                _ => '\0',
            };
            int end = close is '\0' ? -1 : line.IndexOf(close, i + 1);
            if (end < 0)
            {
                word.Append(c);
                bare.Append(c);
                continue;
            }

            quoted |= c is '\'' or '"';
            word.Append(line, i, end - i + 1);
            if (c is '<')
            {
                bare.Append(line, i, end - i + 1);
            }

            i = end;
        }

        if (any)
        {
            tokens.Add((word.ToString(), quoted, bare.ToString()));
        }

        return tokens;
    }
}
