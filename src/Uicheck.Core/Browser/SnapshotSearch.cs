using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The search in the page: the snapshot of the page gives the elements, the table of
/// the session holds their references, and the selector of an element finds it again.
/// </summary>
public static class SnapshotSearch
{
    /// <summary>
    /// Finds the elements of a frame whose name holds the text. The text is looked for
    /// the way it reads, and the case of it does not matter. The snapshot of a frame shows the
    /// frame elements in it, never what they hold: a find reads one frame.
    /// </summary>
    /// <param name="frame">The frame the command addresses.</param>
    /// <param name="text">The text the agent looks for.</param>
    /// <returns>The elements that hold the text, in the order of the frame.</returns>
    [CLSCompliant(false)]
    public static async Task<IReadOnlyList<SnapshotMatch>> FindAsync(IFrame frame, string text)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(text);

        string snapshot = await frame.Locator("body").AriaSnapshotAsync().ConfigureAwait(false);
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
    /// The line of a find or a get whose text matched nothing the page shows: a read that
    /// may wait tells its miss by it.
    /// </summary>
    /// <param name="text">The text as the agent typed it.</param>
    /// <returns>The line of the no-match answer.</returns>
    internal static string NoMatchLine(string text) => "0 matches: \"" + text + "\"";

    /// <summary>
    /// The head of the answer of a find that matched nothing the page shows and names the
    /// hidden matches of the layer instead: a read that may wait tells its miss by it too.
    /// </summary>
    internal const string HiddenHead = "0 visible; ";

    /// <summary>
    /// The answer of a find: the count first, then the matches, and the rest of them in
    /// a spill when there are more of them than the writer shows.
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
        ExitCode code) =>
        FindAnswer(session, text, matches, [], code);

    /// <summary>
    /// The answer of a find with the labeled elements of the layer: the matches of the
    /// snapshot first, with their references, then the labeled elements, each one by the
    /// address of the layer that names it.
    /// </summary>
    /// <param name="session">The session the command runs in: its writer holds the spill.</param>
    /// <param name="text">The text the agent looks for.</param>
    /// <param name="matches">The matches of the page.</param>
    /// <param name="labeled">The labeled elements of the layer; their addresses passed the read of the labeled fields.</param>
    /// <param name="code">The exit code of the answer.</param>
    /// <returns>The answer of the caller.</returns>
    public static Answer FindAnswer(
        HostSession session,
        string text,
        IReadOnlyList<SnapshotMatch> matches,
        IReadOnlyList<LabeledMatch> labeled,
        ExitCode code)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(matches);
        ArgumentNullException.ThrowIfNull(labeled);

        int count = matches.Count + labeled.Count;
        if (count is 0)
        {
            return new Answer(NoMatchLine(text), ExitCode.CheckFalse);
        }

        List<string> items = [];
        foreach (SnapshotMatch match in matches)
        {
            items.Add(match.Role + " " + PageText.Quote(match.Name) + " " + match.Reference);
        }

        foreach (LabeledMatch match in labeled)
        {
            items.Add(LabeledItem(match));
        }

        string noun = count is 1 ? "match" : "matches";
        return session.Writer.List("find", noun, items, code);
    }

    /// <summary>
    /// The labeled elements of the layer for the text of a find: only the ones whose
    /// address is a word of the layer and whose label is not empty; none without a layer.
    /// </summary>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="page">The page of the session.</param>
    /// <param name="text">The text of the find.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The labeled elements; empty when there are none.</returns>
    [CLSCompliant(false)]
    public static async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(
        ISiteLayer? layer,
        IPage page,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(text);

        if (layer is null || text.Length is 0)
        {
            return [];
        }

        return Kept(await layer.LabeledAsync(page, text, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// The labeled elements of the layer for the text of a find, read in the document of a
    /// frame: the frame-aware read of <see cref="LabeledAsync(ISiteLayer?, IPage, string, CancellationToken)"/>,
    /// with the same filter.
    /// </summary>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="frame">The frame the command addresses: the layer reads its document.</param>
    /// <param name="text">The text of the find.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The labeled elements; empty when there are none.</returns>
    [CLSCompliant(false)]
    public static async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(
        ISiteLayer? layer,
        IFrame frame,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(text);

        if (layer is null || text.Length is 0)
        {
            return [];
        }

        return Kept(await layer.LabeledAsync(frame, text, cancellationToken).ConfigureAwait(false));
    }

    // The labeled elements the answer takes: a label that is not empty, and an address that
    // is a word of the layer.
    private static IReadOnlyList<LabeledMatch> Kept(IReadOnlyList<LabeledMatch>? found)
    {
        List<LabeledMatch> kept = [];
        foreach (LabeledMatch match in found ?? [])
        {
            if (match is { Label.Length: > 0 } && IsActWord(match.Address))
            {
                kept.Add(match);
            }
        }

        return kept;
    }

    // One labeled element as the answer shows it: its label is page text, its address is a
    // word of the layer.
    private static string LabeledItem(LabeledMatch match) => "field " + PageText.Quote(match.Label) + " " + match.Address;

    /// <summary>
    /// The answer of a find that matched nothing the page shows: the layer of the site is
    /// asked for the elements that hold the text but are hidden, with the tab that holds
    /// each one; without any, the answer is <c>0 matches</c>. Both are exit 1.
    /// </summary>
    /// <param name="session">The session the command runs in: its layer and its writer.</param>
    /// <param name="frame">The frame the command addresses: the layer reads its document.</param>
    /// <param name="text">The text the agent looks for.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the caller.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> NoMatchAnswerAsync(
        HostSession session,
        IFrame frame,
        string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(text);

        IReadOnlyList<HiddenMatch> hidden = session.Context.Options.SiteLayer is { } layer
            ? await layer.HiddenAsync(frame, text, cancellationToken).ConfigureAwait(false)
            : [];
        if (hidden.Count is 0)
        {
            return new Answer(NoMatchLine(text), ExitCode.CheckFalse);
        }

        List<string> items = [];
        foreach (HiddenMatch match in hidden)
        {
            items.Add(HiddenItem(match));
        }

        string head = HiddenHead + hidden.Count.ToString(CultureInfo.InvariantCulture) + " hidden";
        return session.Writer.Items("find", head, items, ExitCode.CheckFalse);
    }

    // One hidden element as the answer shows it: its name and the tab that holds it are
    // page text; the act address is a word of the layer, and anything else is dropped.
    private static string HiddenItem(HiddenMatch match)
    {
        string item = PageText.Quote(match.Name);
        if (match.Tab is not { } tab)
        {
            return item + " (not on a tab)";
        }

        item += " on tab " + PageText.Quote(tab);
        return match.Act is { } act && IsActWord(act)
            ? item + " (act " + act + ")"
            : item + " (tab header not shown)";
    }

    // Tells whether an act address of the layer may reach the answer as it is: a letter,
    // then letters, digits, _, -, . and @, at most 128 characters.
    private static bool IsActWord(string? act)
    {
        if (act is null || act.Length is 0 or > 128 || !char.IsAsciiLetter(act[0]))
        {
            return false;
        }

        foreach (char character in act)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '.' or '@'))
            {
                return false;
            }
        }

        return true;
    }

    // The name of an element in a selector: the quote and the backslash are escaped.
    private static string Escape(string name)
    {
        return name.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }
}
