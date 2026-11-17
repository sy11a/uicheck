using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The resolver of the addresses of the page: the roles, the test ids, the selectors and
/// the references of the last find or tree, and the bare text, which means find
/// (decision 0002 B5).
/// </summary>
public static class AddressResolver
{
    // The prefixes of the addresses (decision 0002 B5).
    private const string RolePrefix = "role:";
    private const string TestIdPrefix = "testid:";
    private const string CssPrefix = "css:";
    private const string RefPrefix = "ref:";

    /// <summary>
    /// The time an element of an address may take to come; a parked test waits on the
    /// region of a tree no longer than that.
    /// </summary>
    public static TimeSpan ElementWait { get; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Resolves the address of an element of the page.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="text">The address as the agent typed it.</param>
    /// <param name="session">The session the command runs in: its table holds the references.</param>
    /// <param name="command">The name of the command that asks for the address.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The address of the element, or the answer of the caller.</returns>
    [CLSCompliant(false)]
    public static async Task<AddressResolution> ResolveAsync(
        IPage page,
        string text,
        HostSession session,
        string command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        return await ResolveCoreAsync(page, text, session, session.Context.Options.SiteLayer, command, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolves the address of an element of the page without a session: a parked test
    /// has no table of references, so a reference is a usage failure, and the bare text
    /// publishes no references (decision 0002 B11).
    /// </summary>
    /// <param name="page">The page of the test.</param>
    /// <param name="text">The address as the journal held it.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="command">The name of the command that asks for the address.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The address of the element, or the answer of the caller.</returns>
    [CLSCompliant(false)]
    public static async Task<AddressResolution> ResolveAsync(
        IPage page,
        string text,
        ISiteLayer? layer,
        string command,
        CancellationToken cancellationToken) =>
        await ResolveCoreAsync(page, text, session: null, layer, command, cancellationToken).ConfigureAwait(false);

    // Resolves the address: the session, when there is one, holds the references.
    private static async Task<AddressResolution> ResolveCoreAsync(
        IPage page,
        string text,
        HostSession? session,
        ISiteLayer? siteLayer,
        string command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        // The layer of the site is asked first: it owns the addresses of its own site, and
        // a null answer means that the text is not one of them.
        if (siteLayer is { } layer)
        {
            // A page of the layer that is still building itself is waited for: an address
            // read before it is built names nothing yet.
            if (await layer.ReadyAsync(page, cancellationToken).ConfigureAwait(false) is { } notReady)
            {
                return Failure(notReady.Line, notReady.Code);
            }

            AddressResolution? resolved = await layer
                .ResolveAsync(page, command, text, cancellationToken)
                .ConfigureAwait(false);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        try
        {
            return await SelectorAsync(page, text, session, siteLayer, command, cancellationToken).ConfigureAwait(false);
        }
        catch (PlaywrightException exception) when (SelectorError.IsInvalidSelector(exception) && !page.IsClosed)
        {
            // The browser refused to parse the selector of the address: the address of the
            // agent is wrong, the site is fine (issue #138).
            return Failure(BadSelector(text), ExitCode.Usage);
        }
    }

    // The address by its prefix, else the bare text.
    private static async Task<AddressResolution> SelectorAsync(
        IPage page,
        string text,
        HostSession? session,
        ISiteLayer? siteLayer,
        string command,
        CancellationToken cancellationToken)
    {
        if (text.StartsWith(RolePrefix, StringComparison.Ordinal))
        {
            return await RoleAsync(page, text).ConfigureAwait(false);
        }

        if (text.StartsWith(TestIdPrefix, StringComparison.Ordinal))
        {
            return await TestIdAsync(page, text).ConfigureAwait(false);
        }

        if (text.StartsWith(CssPrefix, StringComparison.Ordinal))
        {
            return await CssAsync(page, text).ConfigureAwait(false);
        }

        if (text.StartsWith(RefPrefix, StringComparison.Ordinal))
        {
            return await RefAsync(page, text, session).ConfigureAwait(false);
        }

        // The bare text means find: one match is the element, and more than one is a
        // question the agent has to narrow down.
        return await BareAsync(page, text, session, siteLayer, command, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for the element of an address: an element that does not come in time is not
    /// there, and the text of the browser never reaches the agent (decision 0002 B5).
    /// </summary>
    /// <param name="locator">The locator of the element.</param>
    /// <param name="logical">The address as the agent typed it.</param>
    /// <returns>The answer of the caller; null when the element is there.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer?> WaitAsync(ILocator locator, string logical)
    {
        ArgumentNullException.ThrowIfNull(locator);
        ArgumentNullException.ThrowIfNull(logical);

        try
        {
            await locator.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Attached,
                Timeout = (float)ElementWait.TotalMilliseconds,
            }).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return new Answer("not found: " + logical, ExitCode.CheckFalse);
        }

        return null;
    }

    // The address of a role: role:button[name="Save"].
    private static async Task<AddressResolution> RoleAsync(IPage page, string text)
    {
        string body = text[RolePrefix.Length..];
        string role = body;
        string? name = null;
        int bracket = body.IndexOf('[', StringComparison.Ordinal);
        if (bracket >= 0)
        {
            role = body[..bracket];
            name = Name(body[bracket..]);
        }

        role = role.Trim();
        if (role.Length is 0)
        {
            return Failure("bad role address: " + text, ExitCode.Usage);
        }

        ILocator locator = page.Locator(RoleSelector(role, name));
        int count = await locator.CountAsync().ConfigureAwait(false);
        return Ok(locator, text, RoleSelector(role, name), count);
    }

    // The address of a test id: testid:save.
    private static async Task<AddressResolution> TestIdAsync(IPage page, string text)
    {
        string id = text[TestIdPrefix.Length..].Trim();
        if (id.Length is 0)
        {
            return Failure("bad testid address: " + text, ExitCode.Usage);
        }

        string concrete = "internal:testid=[data-testid=\"" + Escape(id) + "\" s]";
        ILocator locator = page.Locator(concrete);
        int count = await locator.CountAsync().ConfigureAwait(false);
        return Ok(locator, text, concrete, count);
    }

    // The address of a selector: css:#desc.
    private static async Task<AddressResolution> CssAsync(IPage page, string text)
    {
        string selector = text[CssPrefix.Length..].Trim();
        if (selector.Length is 0)
        {
            return Failure("bad css address: " + text, ExitCode.Usage);
        }

        ILocator locator = page.Locator(selector);
        int count = await locator.CountAsync().ConfigureAwait(false);
        return Ok(locator, text, "css=" + selector, count);
    }

    // The address of a reference of the last find or tree: ref:e12. Without a session
    // there is no table of references.
    private static async Task<AddressResolution> RefAsync(IPage page, string text, HostSession? session)
    {
        string reference = text[RefPrefix.Length..].Trim();
        if (session is null)
        {
            return Failure("ref needs a session: " + reference, ExitCode.Usage);
        }

        string? selector = Lookup(session, reference);
        if (selector is null)
        {
            return Failure("unknown ref: " + reference + " (run find or tree)", ExitCode.Usage);
        }

        ILocator locator = page.Locator(selector);
        int count = await locator.CountAsync().ConfigureAwait(false);
        return Ok(locator, text, selector, count);
    }

    // The bare text: it means find. Without a session the matches get no references. The
    // fields the layer knows by a label the page does not tie to them count as matches too:
    // one of them alone is the element of its address in the layer (issue #143).
    private static async Task<AddressResolution> BareAsync(
        IPage page,
        string text,
        HostSession? session,
        ISiteLayer? siteLayer,
        string command,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<SnapshotMatch> matches = await SnapshotSearch.FindAsync(page, text).ConfigureAwait(false);
        if (session is not null)
        {
            SnapshotSearch.Publish(session, matches);
        }

        IReadOnlyList<LabeledMatch> labeled = await SnapshotSearch
            .LabeledAsync(siteLayer, page, text, cancellationToken)
            .ConfigureAwait(false);
        if (labeled.Count > 0)
        {
            return await LabeledBareAsync(page, text, session, siteLayer!, command, matches, labeled, cancellationToken)
                .ConfigureAwait(false);
        }

        if (matches.Count is 0 && session is not null)
        {
            // Nothing the page shows: the layer may know where the text is hidden.
            Answer none = await SnapshotSearch
                .NoMatchAnswerAsync(session, page, text, cancellationToken)
                .ConfigureAwait(false);
            return Failure(none.Line, none.Code);
        }

        if (matches.Count is 0)
        {
            return Failure("0 matches: \"" + text + "\"", ExitCode.CheckFalse);
        }

        if (matches.Count > 1 && session is null)
        {
            return Failure(
                matches.Count.ToString(CultureInfo.InvariantCulture) + " matches: \"" + text + "\" (ambiguous)",
                ExitCode.Usage);
        }

        if (matches.Count > 1 && session is not null)
        {
            // The agent has to say which one it means: the references of the answer do
            // that.
            Answer answer = SnapshotSearch.FindAnswer(session, text, matches, ExitCode.Usage);
            return Failure(answer.Line + " (ambiguous: use a ref)", answer.Code);
        }

        SnapshotMatch match = matches[0];
        ILocator locator = page.Locator(SnapshotSearch.Selector(match));
        return Ok(locator, text, SnapshotSearch.Selector(match), 1);
    }

    // The bare text when the layer knows labeled fields for it: one match in all is the
    // element of the address of the layer, the answer keeps the text of the agent; more
    // are a question the agent has to narrow down.
    private static async Task<AddressResolution> LabeledBareAsync(
        IPage page,
        string text,
        HostSession? session,
        ISiteLayer siteLayer,
        string command,
        IReadOnlyList<SnapshotMatch> matches,
        IReadOnlyList<LabeledMatch> labeled,
        CancellationToken cancellationToken)
    {
        int count = matches.Count + labeled.Count;
        if (count > 1 && session is null)
        {
            return Failure(
                count.ToString(CultureInfo.InvariantCulture) + " matches: \"" + text + "\" (ambiguous)",
                ExitCode.Usage);
        }

        if (count > 1 && session is not null)
        {
            Answer answer = SnapshotSearch.FindAnswer(session, text, matches, labeled, ExitCode.Usage);
            return Failure(answer.Line + " (ambiguous: use a ref or a field address)", answer.Code);
        }

        AddressResolution? resolved = await siteLayer
            .ResolveAsync(page, command, labeled[0].Address, cancellationToken)
            .ConfigureAwait(false);
        if (resolved is null)
        {
            return Failure("not found: " + text, ExitCode.CheckFalse);
        }

        return resolved.Address is { } address
            ? resolved with { Address = address with { Logical = text } }
            : resolved;
    }

    // The answer of a selector the browser refuses. A css: address that holds the prefix
    // again is a selector list written with a prefix per item: the whole list takes one.
    private static string BadSelector(string text)
    {
        string line = "bad selector: " + text;
        return text.StartsWith(CssPrefix, StringComparison.Ordinal)
            && text.IndexOf(CssPrefix, CssPrefix.Length, StringComparison.Ordinal) >= 0
            ? line + " (one css: prefix for the whole selector list)"
            : line;
    }

    // The selector of a role: role=button[name="Save" s].
    internal static string RoleSelector(string role, string? name)
    {
        if (name is null)
        {
            return "role=" + role;
        }

        return "role=" + role + "[name=\"" + Escape(name) + "\" s]";
    }

    // The name of an element in an address: name="Save".
    private static string? Name(string brackets)
    {
        int at = brackets.IndexOf("name=\"", StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        int start = at + "name=\"".Length;
        int end = brackets.IndexOf('"', start);
        return end < 0 ? null : brackets[start..end];
    }

    // The selector of a reference of the table of the session.
    private static string? Lookup(HostSession session, string reference)
    {
        foreach (string entry in session.Refs)
        {
            int split = entry.IndexOf('=', StringComparison.Ordinal);
            if (split < 0)
            {
                continue;
            }

            if (string.Equals(entry[..split], reference, StringComparison.Ordinal))
            {
                return entry[(split + 1)..];
            }
        }

        return null;
    }

    // The name of an element in a selector: the quote and the backslash are escaped.
    private static string Escape(string name)
    {
        return name.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    // The address of the element: an address that names more than one element takes the
    // first one, and the answer of the command says how many there were (decision 0002
    // B5).
    private static AddressResolution Ok(ILocator locator, string logical, string concrete, int count)
    {
        return new()
        {
            Address = new()
            {
                Locator = count > 1 ? locator.First : locator,
                Logical = logical,
                Concrete = concrete,
                Count = count,
            },
        };
    }

    // The answer of the caller: the address names no element.
    private static AddressResolution Failure(string line, ExitCode code) =>
        new() { Failure = new(line, code) };
}
