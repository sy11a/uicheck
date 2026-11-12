using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The search in the page: the snapshot of the page gives the elements, the table of
/// the session holds their references, and the selector of an element finds it again
/// (decision 0002 B5).
/// </summary>
public static class SnapshotSearch
{
    /// <summary>
    /// Finds the elements of the page whose name holds the text. The text is looked for
    /// the way it reads, and the case of it does not matter.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="text">The text the agent looks for.</param>
    /// <returns>The elements that hold the text, in the order of the page.</returns>
    [CLSCompliant(false)]
    public static async Task<IReadOnlyList<SnapshotMatch>> FindAsync(IPage page, string text)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(text);

        string snapshot = await page.Locator("body").AriaSnapshotAsync().ConfigureAwait(false);
        IReadOnlyList<SnapshotLine> lines = Snapshot.Parse(snapshot);
        Dictionary<(string Role, string Name), int> seen = [];
        List<SnapshotMatch> matches = [];
        foreach (SnapshotLine line in lines)
        {
            if (line.Name is null)
            {
                continue;
            }

            (string Role, string Name) key = (line.Role, line.Name);
            int index = seen.GetValueOrDefault(key);
            seen[key] = index + 1;
            if (line.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            {
                matches.Add(new SnapshotMatch(line.Role, line.Name, index));
            }
        }

        return matches;
    }

    /// <summary>
    /// Puts the matches in the table of the session: the table is replaced, and every
    /// match gets a reference of its own.
    /// </summary>
    /// <param name="session">The session the table belongs to.</param>
    /// <param name="matches">The matches of the page.</param>
    /// <param name="scope">The selector of the region the matches live in; null when they live in the whole page.</param>
    public static void Publish(HostSession session, IReadOnlyList<SnapshotMatch> matches, string? scope = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(matches);

        session.ResetRefs();
        foreach (SnapshotMatch match in matches)
        {
            string reference = "e" + session.NextRef().ToString(CultureInfo.InvariantCulture);
            match.Reference = reference;
            session.AddRef(reference + "=" + Selector(match, scope));
        }
    }

    /// <summary>
    /// The selector that finds the element of the match again.
    /// </summary>
    /// <param name="match">The match of the page.</param>
    /// <param name="scope">The selector of the region the element lives in; null when it lives in the whole page.</param>
    /// <returns>The selector of the element.</returns>
    public static string Selector(SnapshotMatch match, string? scope = null)
    {
        ArgumentNullException.ThrowIfNull(match);

        string selector = "role=" + match.Role + "[name=\"" + Escape(match.Name) + "\" s] >> nth="
            + match.Index.ToString(CultureInfo.InvariantCulture);
        return scope is null ? selector : scope + " >> " + selector;
    }

    /// <summary>
    /// The answer of a find: the count first, then the matches, and the rest of them in
    /// a spill when there are more than the writer shows (decision 0002 B2, B5).
    /// </summary>
    /// <param name="session">The session the command runs in: its writer holds the spill.</param>
    /// <param name="text">The text the agent looks for.</param>
    /// <param name="matches">The matches of the page.</param>
    /// <param name="code">The exit code of the answer.</param>
    /// <returns>The answer of the caller.</returns>
    public static Answer FindAnswer(
        HostSession session,
        string text,
        IReadOnlyList<SnapshotMatch> matches,
        ExitCode code)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(matches);

        if (matches.Count is 0)
        {
            return new Answer("0 matches: \"" + text + "\"", ExitCode.CheckFalse);
        }

        List<string> items = [];
        foreach (SnapshotMatch match in matches)
        {
            items.Add(match.Role + " " + PageText.Quote(match.Name) + " " + match.Reference);
        }

        string noun = matches.Count is 1 ? "match" : "matches";
        return session.Writer.List("find", noun, items, code);
    }

    // The name of an element in a selector: the quote and the backslash are escaped.
    private static string Escape(string name)
    {
        return name.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }
}
