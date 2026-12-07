namespace Uicheck.Core;

/// <summary>
/// The words of the dialog command, shared by the command and the plans:
/// <c>dialog accept [&lt;text&gt;]</c> and <c>dialog dismiss</c> arm the answer of the next
/// native dialog of the session, and <c>dialog</c> alone tells the arm. A plan step takes
/// <c>accept</c> or <c>dismiss</c> alone.
/// </summary>
public static class DialogWords
{
    /// <summary>
    /// The word that arms an accept.
    /// </summary>
    public const string Accept = "accept";

    /// <summary>
    /// The word that arms a dismissal.
    /// </summary>
    public const string Dismiss = "dismiss";

    /// <summary>
    /// The most characters of the text a prompt gets on accept.
    /// </summary>
    public const int MaxText = 256;

    /// <summary>
    /// The line of words the command does not take.
    /// </summary>
    public const string Refused = "dialog takes accept [<text>], dismiss, disarm or nothing";

    /// <summary>
    /// The line of a plan step whose words the step does not take.
    /// </summary>
    public const string StepRefused = "dialog takes accept or dismiss";

    /// <summary>
    /// Tells whether the words fit the command: none, <c>dismiss</c> alone, or <c>accept</c> and
    /// maybe the text of a prompt of at most <see cref="MaxText"/> characters.
    /// </summary>
    /// <param name="args">The words of the command.</param>
    /// <returns>True when they fit.</returns>
    public static bool Fit(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args.Count is 0)
        {
            return true;
        }

        if (string.Equals(args[0], Dismiss, StringComparison.Ordinal))
        {
            return args.Count is 1;
        }

        return string.Equals(args[0], Accept, StringComparison.Ordinal) && (Text(args)?.Length ?? 0) <= MaxText;
    }

    /// <summary>
    /// Tells whether the value of a plan step fits: <c>accept</c> or <c>dismiss</c>, exactly.
    /// </summary>
    /// <param name="value">The value of the step.</param>
    /// <returns>True when it fits.</returns>
    public static bool FitStep(string? value) => value is Accept or Dismiss;

    /// <summary>
    /// The text a prompt gets on accept: the rest of the words after <c>accept</c>, joined by one
    /// space; null when there is none.
    /// </summary>
    /// <param name="args">The words of the command.</param>
    /// <returns>The text, or null.</returns>
    public static string? Text(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count > 1 ? string.Join(' ', args.Skip(1)) : null;
    }
}
