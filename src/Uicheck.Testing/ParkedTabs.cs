using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;

namespace Uicheck.Testing;

/// <summary>
/// The tabs of a parked test, as a session of the host keeps them: the page of the test is the
/// first tab, every page its context opens from then on is the next one, and the steps work on
/// the current tab.
/// </summary>
internal static class ParkedTabs
{
    /// <summary>
    /// Registers the engine the check of a frame asks with (see <see cref="FrameReach"/>) with
    /// the driver of the test, as the host does with its own: once for the driver, before its
    /// first context. A driver that refuses it fails the test: no frame could be checked, so none
    /// would be read.
    /// </summary>
    /// <param name="test">The test, whose driver is up.</param>
    /// <returns>The task of the registration.</returns>
    internal static async Task RegisterAsync(ParkedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        try
        {
            await FrameReach.RegisterAsync(test.Playwright).ConfigureAwait(false);
        }
        catch (PlaywrightException)
        {
            throw ParkedSite.Failed("frame check refused by the driver");
        }
    }

    /// <summary>
    /// Starts the tabs of a test on its page: the pages the context opens from now on are tabs.
    /// </summary>
    /// <param name="context">The context of the test.</param>
    /// <param name="page">The page of the test: the first tab, the current one.</param>
    /// <returns>The tabs.</returns>
    internal static TabList Start(IBrowserContext context, IPage page)
    {
        TabList tabs = new(new TabHooks());
        tabs.Watch(context);
        _ = tabs.Adopt(page, current: true);
        return tabs;
    }

    /// <summary>
    /// Replays a tab step as the tab command does.
    /// </summary>
    /// <param name="tabs">The tabs of the test.</param>
    /// <param name="context">The context of the test.</param>
    /// <param name="site">The site of the test.</param>
    /// <param name="args">The words of the step.</param>
    /// <param name="cancellationToken">The token that stops the step.</param>
    /// <returns>The answer of the step.</returns>
    internal static async Task<Answer> RunAsync(
        TabList tabs,
        IBrowserContext context,
        ParkedSite site,
        string[] args,
        CancellationToken cancellationToken)
    {
        if (TabCommand.Usage(args) is { } usage)
        {
            return usage;
        }

        return args[0] switch
        {
            TabWords.New => await TabCommand
                .NewAsync(tabs, tab => tabs.MakeCurrent(tab), context, site.Profile, site.Layer, args[1], cancellationToken)
                .ConfigureAwait(false),
            TabWords.Close => await TabCommand
                .CloseAsync(tabs, TabWords.Number(args[1])!.Value, cancellationToken)
                .ConfigureAwait(false),
            _ => await TabCommand
                .SwitchAsync(
                    tabs,
                    tab => tabs.MakeCurrent(tab),
                    TabWords.Number(args[0])!.Value,
                    site.Profile,
                    TimeProvider.System,
                    cancellationToken)
                .ConfigureAwait(false),
        };
    }

    /// <summary>
    /// Fails the step when the tab it read went meanwhile, with the line the host answers then:
    /// a read of no tab is no result.
    /// </summary>
    /// <param name="tabs">The tabs of the test.</param>
    /// <param name="tab">The tab the step read.</param>
    internal static void StillThere(TabList tabs, Tab tab)
    {
        if (!tabs.IsGone(tab))
        {
            return;
        }

        throw ParkedSite.Failed(TabCommand.CurrentGone(tabs)?.Line ?? "browser closed: run the command again");
    }

    /// <summary>
    /// The page of the current tab. A current tab that went while other tabs are open fails the
    /// step with the line of the host: no other tab is read in its place.
    /// </summary>
    /// <param name="tabs">The tabs of the test.</param>
    /// <returns>The page of the current tab.</returns>
    internal static IPage Current(TabList tabs)
    {
        if (TabCommand.CurrentGone(tabs) is { } gone)
        {
            throw ParkedSite.Failed(gone.Line);
        }

        return tabs.CurrentPage ?? throw ParkedSite.Failed("browser closed: run the command again");
    }

    /// <summary>
    /// Replays a frame step as the frame command does, on the current tab. A current tab that
    /// went while other tabs are open fails the step with the line of the host.
    /// </summary>
    /// <param name="tabs">The tabs of the test.</param>
    /// <param name="site">The site of the test.</param>
    /// <param name="args">The words of the step.</param>
    /// <param name="cancellationToken">The token that stops the step.</param>
    /// <returns>The answer of the step.</returns>
    internal static async Task<Answer> FrameAsync(
        TabList tabs,
        ParkedSite site,
        string[] args,
        CancellationToken cancellationToken)
    {
        return FrameCommand.Usage(args) ?? await FrameCommand
            .SwitchAsync(tabs, CurrentTab(tabs), args[0], site.Layer, site.Profile, TimeProvider.System, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Replays an open step as the open command does: right before the page goes, the current
    /// tab is set at the main frame of its page.
    /// </summary>
    /// <param name="page">The page the step runs in.</param>
    /// <param name="tabs">The tabs of the test; null when it has none.</param>
    /// <param name="site">The site of the test.</param>
    /// <param name="args">The words of the step: the target first.</param>
    /// <param name="cancellationToken">The token that stops the step.</param>
    /// <returns>The answer of the step.</returns>
    internal static async Task<Answer> OpenAsync(
        IPage page,
        TabList? tabs,
        ParkedSite site,
        string[] args,
        CancellationToken cancellationToken)
    {
        // A shell the layer frames is framed on the tab the step runs in, before the answer.
        OpenCommand.Framing? framing = tabs?.Current is { } tab
            ? new OpenCommand.Framing(tabs, tab, TimeProvider.System)
            : null;
        Answer answer = await OpenCommand
            .RunOnPageAsync(page, site.Profile, site.Layer, args, cancellationToken, TopOf(tabs), framing)
            .ConfigureAwait(false);
        return answer;
    }

    // The call that sets the current tab at the main frame of its page.
    private static Action TopOf(TabList? tabs) => () => Top(tabs);

    // Sets the current tab at the main frame of its page; nothing without tabs.
    private static void Top(TabList? tabs)
    {
        if (tabs?.Current is not { } tab)
        {
            return;
        }

        _ = tabs.SetFrame(tab, frame: null);
    }

    /// <summary>
    /// The frame the addressed steps resolve in: the current frame of the current tab, or the
    /// main frame of its page. A current tab that went while other tabs are open fails the step
    /// with the line of the host.
    /// </summary>
    /// <param name="tabs">The tabs of the test.</param>
    /// <returns>The frame.</returns>
    internal static IFrame CurrentFrame(TabList tabs)
    {
        _ = Current(tabs);
        return tabs.CurrentFrame ?? throw ParkedSite.Failed("browser closed: run the command again");
    }

    // The current tab, for a step that works on the tab itself. A current tab that went while
    // other tabs are open fails the step with the line of the host.
    private static Tab CurrentTab(TabList tabs)
    {
        _ = Current(tabs);
        return tabs.Current ?? throw ParkedSite.Failed("browser closed: run the command again");
    }
}
