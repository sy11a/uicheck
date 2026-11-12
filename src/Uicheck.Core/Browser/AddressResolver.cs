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

    // The time an element may take to come.
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(5);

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
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(session);
        cancellationToken.ThrowIfCancellationRequested();

        // The layer of the site is asked first: it owns the addresses of its own site, and
        // a null answer means that the text is not one of them.
        if (session.Context.Options.SiteLayer is { } layer)
        {
            AddressResolution? resolved = await layer
                .ResolveAsync(page, command, text, cancellationToken)
                .ConfigureAwait(false);
            if (resolved is not null)
            {
                return resolved;
            }
        }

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
        return await BareAsync(page, text, session).ConfigureAwait(false);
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
                Timeout = (float)_wait.TotalMilliseconds,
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

    // The address of a reference of the last find or tree: ref:e12.
    private static async Task<AddressResolution> RefAsync(IPage page, string text, HostSession session)
    {
        string reference = text[RefPrefix.Length..].Trim();
        string? selector = Lookup(session, reference);
        if (selector is null)
        {
            return Failure("unknown ref: " + reference + " (run find or tree)", ExitCode.Usage);
        }

        ILocator locator = page.Locator(selector);
        int count = await locator.CountAsync().ConfigureAwait(false);
        return Ok(locator, text, selector, count);
    }

    // The bare text: it means find.
    private static async Task<AddressResolution> BareAsync(IPage page, string text, HostSession session)
    {
        IReadOnlyList<SnapshotMatch> matches = await SnapshotSearch.FindAsync(page, text).ConfigureAwait(false);
        SnapshotSearch.Publish(session, matches);
        if (matches.Count is 0)
        {
            return Failure("0 matches: \"" + text + "\"", ExitCode.CheckFalse);
        }

        if (matches.Count > 1)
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
