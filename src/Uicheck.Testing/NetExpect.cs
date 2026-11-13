namespace Uicheck.Testing;

/// <summary>
/// One listed match of a net step as the journal held it: the method, the status and, when
/// the step asked for a JSON path, the value token of the answer (decision 0002 B11).
/// </summary>
public sealed class NetExpect
{
    /// <summary>
    /// Expects a match without a value.
    /// </summary>
    /// <param name="method">The method token of the match.</param>
    /// <param name="status">The status of the answer of the match.</param>
    public NetExpect(string method, int status)
    {
        ArgumentNullException.ThrowIfNull(method);
        Method = method;
        Status = status;
    }

    /// <summary>
    /// Expects a match with the value token of the JSON path of the step.
    /// </summary>
    /// <param name="method">The method token of the match.</param>
    /// <param name="status">The status of the answer of the match.</param>
    /// <param name="value">The value token verbatim: a quote of page text stays a quote, a
    /// bare word stays bare, so a string and a boolean differ.</param>
    public NetExpect(string method, int status, string value)
        : this(method, status)
    {
        ArgumentNullException.ThrowIfNull(value);
        Value = value;
    }

    /// <summary>
    /// The method token of the match.
    /// </summary>
    public string Method { get; }

    /// <summary>
    /// The status of the answer of the match.
    /// </summary>
    public int Status { get; }

    /// <summary>
    /// The value token of the JSON path; null when the step asked for none.
    /// </summary>
    public string? Value { get; }
}
