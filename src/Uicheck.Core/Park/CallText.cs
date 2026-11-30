namespace Uicheck.Core.Park;

// The text of one call of a parked test: the name of a helper of the fixed list, then its
// arguments. Every text goes through CSharpLiteral; numbers, null and the flags are the
// only other tokens.
internal sealed class CallText
{
    private readonly string _method;
    private readonly List<string> _args = [];
    private bool _tooLong;

    // Starts the call of a helper; the name comes from the fixed list, never from a journal.
    internal CallText(string method) => _method = method;

    // Adds a text as a regular literal.
    internal CallText Text(string value)
    {
        if (CSharpLiteral.TryOf(value, out string literal))
        {
            _args.Add(literal);
        }
        else
        {
            _tooLong = true;
        }

        return this;
    }

    // Adds the texts, in order.
    internal CallText Texts(IEnumerable<string> values)
    {
        foreach (string value in values)
        {
            _ = Text(value);
        }

        return this;
    }

    // Adds a text, or null.
    internal CallText TextOrNull(string? value)
    {
        if (value is null)
        {
            _args.Add("null");
            return this;
        }

        return Text(value);
    }

    // Adds a whole number.
    internal CallText Number(int value)
    {
        _args.Add(CSharpLiteral.Of(value));
        return this;
    }

    // Adds a flag.
    internal CallText Flag(bool value)
    {
        _args.Add(value ? "true" : "false");
        return this;
    }

    // Adds a call built by another call text; null means a literal of it was too long.
    internal CallText Call(string? call)
    {
        if (call is null)
        {
            _tooLong = true;
        }
        else
        {
            _args.Add(call);
        }

        return this;
    }

    // The text of the call; null when a literal of it was too long.
    internal string? Build() => _tooLong ? null : _method + "(" + string.Join(", ", _args) + ")";
}
