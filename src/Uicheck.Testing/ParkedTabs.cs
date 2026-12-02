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
}
