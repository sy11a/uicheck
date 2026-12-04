using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

namespace Uicheck.Core.Browser;

/// <summary>
/// The tab command: <c>tab t&lt;n&gt;</c> makes an open tab the current one,
/// <c>tab new &lt;target&gt;</c> opens a target of the site in a new tab and makes it current,
/// and <c>tab close t&lt;n&gt;</c> closes a tab. A tab that never came is a usage failure (exit 2):
/// the words name no tab the agent may work on. A tab that came and went answers that it closed
/// (exit 3), as a closed browser does: the site, or the agent, closed it.
/// </summary>
public sealed class TabCommand : BrowserCommand
{
    /// <summary>
    /// Starts the tab command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public TabCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "tab";

    /// <inheritdoc/>
    protected override bool NeedsCurrentTab => false;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) => Usage(args.ToArray());

    /// <summary>
    /// The refusal of the words of a tab command before the browser comes up.
    /// </summary>
    /// <param name="args">The words of the command.</param>
    /// <returns>Null when the words may run; the answer of the caller otherwise.</returns>
    public static Answer? Usage(IReadOnlyList<string> args) =>
        TabWords.Fit(args) ? null : new Answer(TabWords.Refused, ExitCode.Usage);

    /// <summary>
    /// The answer of a step whose current tab went while other tabs are open, as the commands of
    /// the host give it: no other tab is read in its place. Null when the current tab is there,
    /// or when no open tab is left.
    /// </summary>
    /// <param name="tabs">The tabs.</param>
    /// <returns>The answer, exit 2; null when the step may run.</returns>
    [CLSCompliant(false)]
    public static Answer? CurrentGone(TabList tabs)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        return TabAnswers.Closed(tabs);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (Usage(args) is { } usage)
        {
            return usage;
        }

        if (session.Browser is not SessionBrowser { Context: { } context } browser)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        SiteProfile? profile = session.Context.Options.Profile;
        TimeProvider time = session.Context.Time;
        Tab? before = browser.Tabs.Current;
        Answer answer = args[0] switch
        {
            TabWords.New => await NewAsync(
                browser.Tabs,
                tab => browser.SwitchTo(tab),
                context,
                profile!,
                session.Context.Options.SiteLayer,
                args[1],
                cancellationToken).ConfigureAwait(false),
            TabWords.Close => await CloseAsync(browser.Tabs, TabWords.Number(args[1])!.Value, cancellationToken).ConfigureAwait(false),
            _ => await SwitchAsync(browser.Tabs, tab => browser.SwitchTo(tab), TabWords.Number(args[0])!.Value, profile, time, cancellationToken)
                .ConfigureAwait(false),
        };

        // The references of the last find or tree name elements of the page and the frame they
        // came from: a command that leaves the current tab (a switch to another tab, a new tab, the
        // close of the current one) lets them go. A switch to the current tab keeps them.
        if (!ReferenceEquals(browser.Tabs.Current, before))
        {
            session.ResetRefs();
        }

        return answer;
    }

    /// <summary>
    /// Makes an open tab the current one: a tab that has not come yet is waited for a moment (a
    /// gesture may have opened it). The answer names the tab and its URL.
    /// </summary>
    /// <param name="tabs">The tabs of the session.</param>
    /// <param name="switchTo">Makes the tab current for its owner: false when the tab went.</param>
    /// <param name="number">The number of the tab.</param>
    /// <param name="profile">The profile of the site; null when there is none.</param>
    /// <param name="time">The clock of the wait.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> SwitchAsync(
        TabList tabs,
        Func<Tab, bool> switchTo,
        int number,
        SiteProfile? profile,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(switchTo);

        Tab? tab = await tabs.FindAsync(number, TabAnswers.Wait, time, cancellationToken).ConfigureAwait(false);
        if (tab is null || !switchTo(tab))
        {
            return TabAnswers.Missing(tabs, number);
        }

        return new Answer("switched to " + tab.Id + " " + TabAnswers.Shown(tab.Page.Url, profile), ExitCode.Ok);
    }

    /// <summary>
    /// Opens a target in a new tab: the target is checked before any page is made, the page is
    /// claimed as the core's own and followed by the layer before it navigates, then the open
    /// runs in it as the open command runs. The new tab is current once the open answered 0
    /// (<c>new tab t&lt;n&gt;: </c> and the answer of the open). An open that answered anything
    /// else closes the new tab and keeps the current one (<c>new tab failed: </c>, the answer of
    /// the open, and <c>; current t&lt;n&gt;</c>, with the exit of the open); an open that threw
    /// closes it too, and its failure is the answer.
    /// </summary>
    /// <param name="tabs">The tabs of the session.</param>
    /// <param name="switchTo">Makes the tab current for its owner: false when the tab went.</param>
    /// <param name="context">The context of the tabs.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="target">The target, as the open command takes it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> NewAsync(
        TabList tabs,
        Func<Tab, bool> switchTo,
        IBrowserContext context,
        SiteProfile profile,
        ISiteLayer? layer,
        string target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(switchTo);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(target);

        if (OpenCommand.Target(profile, layer, target, out _) is null)
        {
            // A target that names no page makes no page.
            return new Answer("open needs an http or https URL", ExitCode.Usage);
        }

        Tab tab = await MakeAsync(tabs, context, cancellationToken).ConfigureAwait(false);
        Answer opened;
        try
        {
            opened = await OpenCommand.RunOnPageAsync(tab.Page, profile, layer, [target], cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The open failed: the new tab goes, unsaid, and the failure is the answer.
            tabs.Discard(tab.Page);
            throw;
        }

        if (opened.Code is not ExitCode.Ok)
        {
            // The open failed: the new tab goes unsaid, and the current tab stays the one the
            // agent knows.
            tabs.Discard(tab.Page);
            return new Answer("new tab failed: " + opened.Line + "; current " + (tabs.Current?.Id ?? "none"), opened.Code);
        }

        if (!switchTo(tab))
        {
            // The new page went while it opened: the answer of the open says nothing of it.
            return TabAnswers.Missing(tabs, tab.Number);
        }

        tabs.Said(tab);
        return new Answer("new tab " + tab.Id + ": " + opened.Line, opened.Code);
    }

    /// <summary>
    /// Closes an open tab, waiting for the close a short time only (it goes on alone after it).
    /// The last open tab stays: the session ends with <c>stop</c>. A closed current tab leaves no
    /// current tab: the answer says which tabs are open.
    /// </summary>
    /// <param name="tabs">The tabs of the session.</param>
    /// <param name="number">The number of the tab.</param>
    /// <param name="cancellationToken">The token that stops the wait.</param>
    /// <returns>The answer of the command.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> CloseAsync(TabList tabs, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tabs);

        (Tab? tab, bool wasCurrent, bool last) = tabs.Take(number);
        if (tab is null)
        {
            return TabAnswers.Missing(tabs, number);
        }

        if (last)
        {
            return new Answer("tab " + tab.Id + " is the last tab: stop ends the session", ExitCode.Usage);
        }

        await ClosePageAsync(tab.Page, cancellationToken).ConfigureAwait(false);
        string after = wasCurrent
            ? "no current tab: open tabs " + TabAnswers.Ids(tabs.Open) + ", switch with tab <n>"
            : "current " + (tabs.Current?.Id ?? "none");
        return new Answer("closed tab " + tab.Id + "; " + after, ExitCode.Ok);
    }

    // Makes the page of a new tab in the window of its making, claims it and adopts it, not
    // current yet. The page may take the time of a reopen; a page that comes after nobody waits
    // any more (the time is up, or the token stopped the wait) is let go when it comes.
    private static async Task<Tab> MakeAsync(TabList tabs, IBrowserContext context, CancellationToken cancellationToken)
    {
        TabMaking? window = tabs.BeginMaking();
        try
        {
            Task<IPage> made = context.NewPageAsync();
            IPage page;
            try
            {
                page = await made.WaitAsync(ReopenTimeout, TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is OperationCanceledException or TimeoutException)
            {
                HandOver.Observe(LetGoAsync(tabs, window, made));
                window = null;
                throw;
            }

            window.Claim(page);
            return tabs.Adopt(page, current: false);
        }
        finally
        {
            window?.Dispose();
        }
    }

    // Lets go of a page whose making nobody waits for any more, and owns the window of its making.
    // The context may have reported the page already, so it is held in the window: the window
    // stays open until the making ends and the page is let go (claimed and closed), so it never
    // becomes a tab. The window stays open the close timeout at most; the pages of the site held
    // in it become tabs when it ends. From then on the making is abandoned: a page that comes
    // without an opener may be its page and is held, never a tab, until the making ends or the
    // time of a reopen is up; a page that comes later still is let go when it comes.
    private static async Task LetGoAsync(TabList tabs, TabMaking window, Task<IPage> made)
    {
        using (window)
        {
            try
            {
                tabs.Discard(await made.WaitAsync(CloseTimeout, TimeProvider.System, CancellationToken.None).ConfigureAwait(false));
                return;
            }
            catch (TimeoutException)
            {
                // The making goes on alone: it is abandoned before the window ends.
                tabs.Abandon();
            }
        }

        IPage? late = null;
        try
        {
            late = await made.WaitAsync(ReopenTimeout, TimeProvider.System, CancellationToken.None).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The making goes on past the time of a reopen: its page is let go when it comes.
        }
        finally
        {
            tabs.Abandoned(late);
        }

        if (late is not null)
        {
            return;
        }

        tabs.Discard(await made.WaitAsync(CancellationToken.None).ConfigureAwait(false));
    }

    // Closes a page and waits for it the close timeout of the commands at most, or until the
    // token stops the wait; the close goes on alone after it, its failure read when it comes.
    private static async Task ClosePageAsync(IPage page, CancellationToken cancellationToken)
    {
        Task close = page.CloseAsync();
        try
        {
            await close.WaitAsync(CloseTimeout, TimeProvider.System, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is PlaywrightException or TimeoutException)
        {
            // The page is gone already, or its close goes on alone.
            HandOver.Observe(close);
        }
        catch (OperationCanceledException)
        {
            HandOver.Observe(close);
            throw;
        }
    }
}
