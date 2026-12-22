using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;

namespace Uicheck.Acuui;

/// <summary>
/// The act on an action whose toolbar element sits hidden in a closed menu or is made when the
/// menu opens: the button that owns the menu is clicked, the item is waited for and clicked. The
/// button is the hidden item's opener found from the DOM around it, or else the parent action
/// element when the action has a parent action.
/// </summary>
internal static class ToolbarMenu
{
    // The time an opened menu may take to show its item.
    private static readonly TimeSpan _menuWait = TimeSpan.FromSeconds(3);

    // The time a click on the button of the menu may take.
    private static readonly TimeSpan _openClick = TimeSpan.FromSeconds(10);

    // The button that owns the closed menu of a hidden element, or null. The menu is the highest
    // hidden ancestor of the element under a shown one, the box. The button is, in this order: a
    // shown element outside the menu whose aria-controls names the menu or an element between it
    // and the item; else, in a box that is not the body, the one shown button-like element of the
    // box outside the menu (the outermost of nested ones); else the one of them with aria-haspopup.
    private const string OpenerScript =
        "e=>{const shown=n=>n.getClientRects().length>0&&getComputedStyle(n).visibility!=='hidden';"
        + "let menu=e;while(menu.parentElement&&!shown(menu.parentElement)){menu=menu.parentElement;}"
        + "const box=menu.parentElement;if(!box){return null;}"
        + "const ids=[];for(let n=e;n&&n!==box;n=n.parentElement){if(n.id){ids.push(n.id);}}"
        + "for(const c of e.ownerDocument.querySelectorAll('[aria-controls]')){"
        + "if(!menu.contains(c)&&shown(c)&&c.getAttribute('aria-controls').split(/\\s+/).some(t=>ids.includes(t))){return c;}}"
        + "if(box===e.ownerDocument.body||box===e.ownerDocument.documentElement){return null;}"
        + "const all=[...box.querySelectorAll('button,[role=\"button\"],[aria-haspopup],[data-cmd]')]"
        + ".filter(c=>!menu.contains(c)&&shown(c));"
        + "const near=all.filter(c=>!all.some(o=>o!==c&&o.contains(c)));if(near.length===1){return near[0];}"
        + "const popup=near.filter(c=>{const h=c.getAttribute('aria-haspopup');return h!==null&&h!=='false';});"
        + "return popup.length===1?popup[0]:null;}";

    // The name of the button: its aria-label, else its title, else the text of its tooltip
    // content, else its text without the menu items that carry a non-empty data-cmd attribute.
    // Page text; whitespace is left as it is and the quote collapses it.
    private const string LabelScript =
        "e=>{const aria=e.getAttribute('aria-label');if(aria){return aria;}"
        + "const title=e.getAttribute('title');if(title){return title;}"
        + "for(const tip of e.querySelectorAll('.tooltip-content')){"
        + "const text=tip.textContent||'';if(text.trim()){return text;}}"
        + "const copy=e.cloneNode(true);"
        + "for(const item of copy.querySelectorAll('[data-cmd]')){"
        + "if(item.getAttribute('data-cmd')){item.remove();}}"
        + "return copy.textContent||'';}";

    /// <summary>
    /// Acts on an action through its menu: when no element of the action is shown and a hidden
    /// one sits in a menu whose button is found, the button is clicked, the item is waited for
    /// and clicked. When the action has a parent action and no element of it is shown, either no
    /// element is on the page yet or a hidden element has no button found, the parent element is
    /// clicked and the item is waited for and clicked. Null when this is not such a case: an
    /// element of the action is shown, or no button opens the menu; the address is resolved as
    /// before then.
    /// </summary>
    /// <param name="frame">The frame of the screen.</param>
    /// <param name="text">The address as the agent typed it.</param>
    /// <param name="selectors">The selectors of the elements of the action, shown or hidden, in their order.</param>
    /// <param name="parentActionName">The id of the parent action whose menu holds the action; null when it has none.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <param name="parentCommandName">The command name of the parent action, the value of its data-cmd attribute; null when it is unknown.</param>
    /// <returns>The answer of the act, or null.</returns>
    public static async Task<AddressResolution?> ActAsync(
        IFrame frame,
        string text,
        IReadOnlyList<string> selectors,
        string? parentActionName,
        CancellationToken cancellationToken,
        string? parentCommandName = null)
    {
        List<string> hidden = [];
        foreach (string selector in selectors)
        {
            int visible = await PageCall
                .BoundAsync(frame.Locator(selector + ":visible").CountAsync(), PageCall.Bound, cancellationToken)
                .ConfigureAwait(false);
            if (visible > 0)
            {
                return null;
            }

            int all = await PageCall
                .BoundAsync(frame.Locator(selector).CountAsync(), PageCall.Bound, cancellationToken)
                .ConfigureAwait(false);
            if (all > 0)
            {
                hidden.Add(selector);
            }
        }

        foreach (string selector in hidden)
        {
            IJSHandle handle = await PageCall
                .BoundOwnedAsync(frame.Locator(selector).First.EvaluateHandleAsync(OpenerScript), PageCall.Bound, cancellationToken)
                .ConfigureAwait(false);
            try
            {
                // A type check instead of AsElement: on a non-element handle (the opener
                // script returned null) that call throws in the pinned Playwright version,
                // while this pattern match is false.
                if (handle is IElementHandle opener)
                {
                    return await ThroughAsync(frame, text, selector, opener, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                await handle.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (string.IsNullOrEmpty(parentActionName) || selectors.Count is 0)
        {
            return null;
        }

        return await ThroughParentAsync(frame, text, selectors, parentActionName, parentCommandName, cancellationToken)
            .ConfigureAwait(false);
    }

    // The button that owns the menu of the action, named by the parent action of the wrapper:
    // the shown parent element is clicked, the first visible copy of the action is waited for
    // and clicked. Null when no parent element is shown.
    private static async Task<AddressResolution?> ThroughParentAsync(
        IFrame frame,
        string text,
        IReadOnlyList<string> selectors,
        string parentActionName,
        string? parentCommandName,
        CancellationToken cancellationToken)
    {
        List<string> parents = [];
        if (ScreenAddress.IsSafeId(parentActionName))
        {
            parents.Add("#" + parentActionName);
        }

        if (ScreenAddress.IsSafeActionName(parentCommandName))
        {
            parents.Add(ScreenAddress.CommandElementSelector(parentCommandName!));
        }

        foreach (string parent in parents)
        {
            ILocator opener = frame.Locator(parent + ":visible");
            int visible = await PageCall
                .BoundAsync(opener.CountAsync(), PageCall.Bound, cancellationToken)
                .ConfigureAwait(false);
            if (visible is 0)
            {
                continue;
            }

            return await ThroughParentOpenerAsync(frame, text, selectors, opener.First, cancellationToken)
                .ConfigureAwait(false);
        }

        return null;
    }

    // Opens the menu with the shown parent opener, waits for the first visible copy of the
    // action and clicks it.
    private static async Task<AddressResolution> ThroughParentOpenerAsync(
        IFrame frame,
        string text,
        IReadOnlyList<string> selectors,
        ILocator opener,
        CancellationToken cancellationToken)
    {
        string label = await PageCall
            .BoundAsync(opener.EvaluateAsync<string>(LabelScript), PageCall.Bound, cancellationToken)
            .ConfigureAwait(false);
        string menu = PageText.Quote(label);
        string missing = "not found: " + text + " (menu " + menu + " did not show it)";
        ILocator? item = null;
        string? shown = null;
        try
        {
            await PageCall
                .BoundAsync(
                    opener.ClickAsync(new LocatorClickOptions { Timeout = (float)_openClick.TotalMilliseconds }),
                    _openClick + PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
            long start = TimeProvider.System.GetTimestamp();
            while (item is null && TimeProvider.System.GetElapsedTime(start) < _menuWait)
            {
                foreach (string selector in selectors)
                {
                    ILocator visible = frame.Locator(selector + ":visible");
                    int count = await PageCall
                        .BoundAsync(visible.CountAsync(), PageCall.Bound, cancellationToken)
                        .ConfigureAwait(false);
                    if (count > 0)
                    {
                        item = visible.First;
                        shown = selector + ":visible";
                        break;
                    }
                }

                if (item is null)
                {
                    await Task.Delay(AcuuiLayer.ReadyRetry, TimeProvider.System, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is TimeoutException or PlaywrightException)
        {
            // The button did not take the click, or the menu did not show the item in time.
            return AcuuiLayer.Failure(missing, ExitCode.CheckFalse);
        }

        if (item is null || shown is null)
        {
            return AcuuiLayer.Failure(missing, ExitCode.CheckFalse);
        }

        Answer clicked = await ActCommand
            .ClickAsync(new Address { Locator = item, Logical = text, Concrete = shown, Count = 1 }, layer: null, cancellationToken)
            .ConfigureAwait(false);
        return new()
        {
            Direct = clicked.Code is ExitCode.Ok
                ? clicked with { Line = clicked.Line + " (via menu " + menu + ")" }
                : clicked,
        };
    }

    // Opens the menu with its button, waits for the item and clicks it.
    private static async Task<AddressResolution> ThroughAsync(
        IFrame frame,
        string text,
        string selector,
        IElementHandle opener,
        CancellationToken cancellationToken)
    {
        string label = await PageCall
            .BoundAsync(opener.EvaluateAsync<string>(LabelScript), PageCall.Bound, cancellationToken)
            .ConfigureAwait(false);
        string menu = PageText.Quote(label);
        string missing = "not found: " + text + " (menu " + menu + " did not show it)";
        string shown = selector + ":visible";
        ILocator item = frame.Locator(shown).First;
        try
        {
            await PageCall
                .BoundAsync(
                    opener.ClickAsync(new ElementHandleClickOptions { Timeout = (float)_openClick.TotalMilliseconds }),
                    _openClick + PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
            await PageCall
                .BoundAsync(
                    item.WaitForAsync(new LocatorWaitForOptions
                    {
                        State = WaitForSelectorState.Visible,
                        Timeout = (float)_menuWait.TotalMilliseconds,
                    }),
                    _menuWait + PageCall.Bound,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is TimeoutException or PlaywrightException)
        {
            // The button did not take the click, or the menu did not show the item in time.
            return AcuuiLayer.Failure(missing, ExitCode.CheckFalse);
        }

        Answer clicked = await ActCommand
            .ClickAsync(new Address { Locator = item, Logical = text, Concrete = shown, Count = 1 }, layer: null, cancellationToken)
            .ConfigureAwait(false);
        return new()
        {
            Direct = clicked.Code is ExitCode.Ok
                ? clicked with { Line = clicked.Line + " (via menu " + menu + ")" }
                : clicked,
        };
    }
}
