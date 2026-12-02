using System.Runtime.CompilerServices;
using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The net tables of the tabs, fed by the network events of the context. Playwright reports a
/// page the site opened only once its first document committed, but it sends the requests, the
/// responses and the failures of that page on the context at once, with the frame of the request
/// and no page yet; that frame becomes the main frame of the page once it is reported. The frame
/// of a request cannot be read at all while it has no page, so the document request of a popup
/// not reported yet is held without a frame, by its URL, and handed to the page reported at that
/// URL, the newest such hold first; a hold no page takes stays until the most holds are reached or
/// a mark lets go of them. Any other request whose frame cannot be read (a service worker's, or,
/// rarely, one of a popup before its first commit is reported) is counted and left out. An event
/// of a page that exists but is no tab yet (held while the core makes a page) is held with the top
/// frame of its request, in order, and handed to the tab of that page when the tab is added. So
/// the first requests of a popup are in its table with their state, and the wait of the net for
/// the requests on their way still works. Every event is stamped with the generation of the
/// tables it arrived in, so an event that arrived before a mark never shows after it, wherever it
/// waited. A dedicated worker's requests carry the frame of the page that started the worker, so
/// they go to its tab.
/// </summary>
public sealed partial class TabList
{
    // The most top frames whose events are held at once; past it the oldest goes.
    private const int MaxEarlyFrames = 16;

    // The most events held for one top frame; past it they are counted and dropped.
    private const int MaxEarlyEvents = 500;

    // The held events by the top frame of their requests, and the order the frames came in. Under
    // the gate.
    private readonly Dictionary<IFrame, EarlyNet> _early = [with(ReferenceEqualityComparer.Instance)];
    private readonly List<IFrame> _earlyOrder = [];

    // The held events of the document requests whose frame cannot be read (a document of a popup
    // not reported yet: the frame of its request has no page), oldest first. Each is matched to
    // the page reported at its URL, the newest such first; one no page takes stays until the most
    // holds are reached or a mark. Under the gate.
    private readonly List<EarlyNet> _frameless = [];

    // The frameless hold each held page took when it was reported, until it becomes a tab or not.
    // Under the gate.
    private readonly Dictionary<IPage, EarlyNet> _heldDocuments = [with(ReferenceEqualityComparer.Instance)];

    // The owner of each request seen: its tab, or the held events of its top frame. Weakly, so a
    // request that is gone takes its owner with it.
    private readonly ConditionalWeakTable<IRequest, object> _owners = [];

    // The kinds of a network event.
    internal enum NetKind
    {
        Request,
        Response,
        Failed,
    }

    // The generation of the tables: one more at every reset of them (ResetAll). Under the gate.
    private long _generation;

    // The pages whose tab went (closed, dropped, over the cap): their late events are dropped,
    // never held. Weakly, so a page that is gone takes its note with it.
    private readonly ConditionalWeakTable<IPage, object> _gonePages = [];

    // The network events held and dropped since the start, counted.
    internal int DroppedNetEvents { get; private set; }

    // Takes the network events of the context.
    private void WatchNet(IBrowserContext context)
    {
        context.Request += (_, request) => Route(new NetEvent(NetKind.Request, request, Response: null, Generation: 0));
        context.Response += (_, response) => Route(new NetEvent(NetKind.Response, response.Request, response, Generation: 0));
        context.RequestFailed += (_, request) => Route(new NetEvent(NetKind.Failed, request, Response: null, Generation: 0));
    }

    // Gives a network event to the table of its tab, or holds it with the top frame of its request
    // while its page is no tab. What the request tells (its frame, its page, its URL) is read
    // outside the gate; an event whose request has no frame that can be read and is no navigation
    // (a service worker's, or one of a popup not reported yet) is dropped and counted, one of a
    // page the core claimed is left out. The
    // events of one tab keep their order: while held events are handed over, new ones queue behind
    // them. Never throws.
    private void Route(NetEvent arrived)
    {
        NetOrigin origin = Origin(arrived.Request);
        Tab? tab;
        NetEvent net;
        lock (_gate)
        {
            if (_detached)
            {
                return;
            }

            // The event carries the generation of the tables it arrived in: a reset after it
            // makes it an event of an earlier table wherever it waits.
            net = arrived with { Generation = _generation };
            tab = origin.Source switch
            {
                NetSource.Frameless => Frameless(net, origin),
                NetSource.Unreadable => Unread(),
                _ => Owner(net, origin),
            };
            if (tab is null)
            {
                return;
            }

            if (tab.Early is { } draining)
            {
                Hold(draining, net);
                return;
            }
        }

        Deliver(tab, net);
    }

    // The tab an event goes to now, under the gate; null when it was held or left out.
    private Tab? Owner(NetEvent net, NetOrigin origin)
    {
        if (_owners.TryGetValue(net.Request, out object? owner))
        {
            return Known(owner, net);
        }

        (IFrame? top, IPage? page) = (origin.Top, origin.Page);
        Tab? tab = page is null ? null : Array.Find(_open, open => ReferenceEquals(open.Page, page));
        if (tab is not null)
        {
            _owners.AddOrUpdate(net.Request, tab);
            return tab;
        }

        // An event that belongs to no tab is held only for a page that exists and may still become
        // a tab (one held while the core makes a page, or one between its page object and its
        // page event): one with no top frame, of a frame that left its page, or of a page the core
        // claimed or whose tab went, is dropped and never takes the place of such a page's events.
        // A request of a live tab's page went to that tab above, whatever the state of its frame
        // (a removed iframe's unload beacon).
        if (top is null || origin.Detached || (page is not null && (_claimed.TryGetValue(page, out _) || _gonePages.TryGetValue(page, out _))))
        {
            return null;
        }

        EarlyNet held = Early(top);
        _owners.AddOrUpdate(net.Request, held);
        Hold(held, net);
        return null;
    }

    // The tab of an event of a document request whose frame cannot be read yet, under the gate: the
    // tab its request went to, else the request is held with the requests it was redirected from
    // (or alone), to be matched by URL when its page is reported (TakeDocument). Null when held or
    // dropped. A hop whose earlier hop's hold went starts a hold of its own.
    private Tab? Frameless(NetEvent net, NetOrigin origin)
    {
        if (_owners.TryGetValue(net.Request, out object? owner))
        {
            return Known(owner, net);
        }

        EarlyNet held = origin.From is { } from && _owners.TryGetValue(from, out object? chain) && chain is EarlyNet { Tab: null, Gone: false } redirected
            ? redirected
            : NewFrameless();
        held.Url = origin.Url;
        _owners.AddOrUpdate(net.Request, held);
        Hold(held, net);
        return null;
    }

    // The tab of an event of a request seen before, under the gate: null when the event was held
    // with the hold of its request, or dropped and counted because that hold went.
    private Tab? Known(object owner, NetEvent net)
    {
        if (owner is not EarlyNet early)
        {
            return (Tab)owner;
        }

        if (early.Tab is { } tab)
        {
            return tab;
        }

        if (early.Gone)
        {
            DroppedNetEvents++;
            return null;
        }

        Hold(early, net);
        return null;
    }

    // An event whose request tells no frame that can be read and is no navigation (a service
    // worker's, one of a popup not reported yet, or one Playwright cannot place at all): dropped
    // and counted, under the gate.
    private Tab? Unread()
    {
        DroppedNetEvents++;
        return null;
    }

    // A new hold for a frameless document request; past the most held, the oldest goes. Under the
    // gate.
    private EarlyNet NewFrameless()
    {
        if (_frameless.Count >= MaxEarlyFrames)
        {
            Lose(_frameless[0]);
            _frameless.RemoveAt(0);
        }

        EarlyNet early = new();
        _frameless.Add(early);
        return early;
    }

    // A URL without its fragment, as a document request and the URL of its page compare.
    private static string? Bare(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) ? parsed.GetLeftPart(UriPartial.Query) : null;

    // The held events of a top frame, made when none are held; past the most frames the oldest
    // goes. Under the gate.
    private EarlyNet Early(IFrame top)
    {
        if (_early.TryGetValue(top, out EarlyNet? early))
        {
            return early;
        }

        if (_earlyOrder.Count >= MaxEarlyFrames)
        {
            IFrame oldest = _earlyOrder[0];
            _earlyOrder.RemoveAt(0);
            if (_early.Remove(oldest, out EarlyNet? gone))
            {
                Lose(gone);
            }
        }

        early = new EarlyNet();
        _early[top] = early;
        _earlyOrder.Add(top);
        return early;
    }

    // Holds an event, under the gate: past the most events it is counted and dropped.
    private void Hold(EarlyNet early, NetEvent net)
    {
        if (early.Events.Count >= MaxEarlyEvents)
        {
            DroppedNetEvents++;
            return;
        }

        early.Events.Add(net);
    }

    // Hands the held events of a new tab's page to the tab, under the gate: first the document
    // request held without a frame that the page took when it was reported, then the events held
    // with its main frame. From now on the events of those requests go to the tab, behind the held
    // ones (Drain).
    private void Inherit(Tab tab, IFrame? main, EarlyNet? document)
    {
        if (document is not null)
        {
            document.Tab = tab;
            tab.Early = document;
        }

        if (main is null || !_early.Remove(main, out EarlyNet? early))
        {
            return;
        }

        _ = _earlyOrder.Remove(main);
        early.Tab = tab;
        if (tab.Early is { } first)
        {
            // One queue keeps the order: the document first, then the rest of the page.
            first.Events.AddRange(early.Events);
            early.Events.Clear();
            return;
        }

        tab.Early = early;
    }

    // The frameless hold of a page reported now, under the gate: the newest held at its URL, taken
    // out of the waiting ones; null when none is held there. The others stay: pages are reported
    // in no fixed order against their requests, so no other page's report tells that a hold is
    // no page's.
    private EarlyNet? TakeDocument(string? url)
    {
        int index = url is null ? -1 : _frameless.FindLastIndex(held => string.Equals(held.Url, url, StringComparison.Ordinal));
        if (index < 0)
        {
            return null;
        }

        EarlyNet document = _frameless[index];
        _frameless.RemoveAt(index);
        return document;
    }

    // Lets go of the frameless hold a held page took, when the page becomes no tab. Under the gate.
    private void LoseDocument(IPage page)
    {
        if (!_heldDocuments.Remove(page, out EarlyNet? document))
        {
            return;
        }

        Lose(document);
    }

    // Lets go of every frameless hold, at a mark: what they hold never shows after it. Under the
    // gate.
    private void LoseFrameless()
    {
        foreach (EarlyNet held in _frameless)
        {
            Lose(held);
        }

        foreach (EarlyNet held in _heldDocuments.Values)
        {
            Lose(held);
        }

        _frameless.Clear();
        _heldDocuments.Clear();
    }

    // A hold that goes before it has a tab: its events are counted and dropped, and so is every
    // later event of its requests. Under the gate.
    private void Lose(EarlyNet early)
    {
        DroppedNetEvents += early.Events.Count;
        early.Events.Clear();
        early.Gone = true;
    }

    // Notes that the page of a tab went: its late events are dropped. Under the gate.
    private void Went(Tab tab) => _gonePages.AddOrUpdate(tab.Page, _claim);

    // Forgets the held events of a top frame whose page is no tab and never will be. Under the gate.
    private void Forget(IFrame? main)
    {
        if (main is null || !_early.Remove(main, out EarlyNet? early))
        {
            return;
        }

        _ = _earlyOrder.Remove(main);
        Lose(early);
    }

    // Gives the held events of a new tab to its table, in order, until none is left; the events
    // that come meanwhile queue behind them. Outside the gate.
    private void Drain(Tab tab)
    {
        while (true)
        {
            NetEvent[] batch;
            lock (_gate)
            {
                if (tab.Early is not { } early)
                {
                    return;
                }

                if (early.Events.Count is 0)
                {
                    tab.Early = null;
                    return;
                }

                batch = [.. early.Events];
                early.Events.Clear();
            }

            foreach (NetEvent net in batch)
            {
                Deliver(tab, net);
            }
        }
    }

    // Gives an event to the table of a tab. Outside the gate.
    private static void Deliver(Tab tab, NetEvent net)
    {
        if (net.Kind is NetKind.Request)
        {
            tab.Net.AddRequest(net.Request, net.Generation);
        }
        else if (net.Response is { } response)
        {
            tab.Net.AddResponse(response, net.Generation);
        }
        else
        {
            tab.Net.FailRequest(net.Request, net.Generation);
        }
    }

    // Where a request comes from, as it tells it now: its top frame, the page of the top frame, and
    // whether that top frame left its page (a removed iframe is its own top). Playwright refuses
    // the frame of any request whose frame has no page yet. Such a request is frameless when it is
    // a navigation (a document of a popup not reported yet), with the request it was redirected
    // from and its URL without the fragment; any other is unreadable (a service worker's, or one
    // of a popup not reported yet). A request with neither a frame nor a service worker makes the
    // getter fail with a null reference: unreadable too, since an exception out of the handler of
    // an event would close the connection. Read outside the gate.
    private static NetOrigin Origin(IRequest request)
    {
        IFrame frame;
        try
        {
            frame = request.Frame;
        }
        catch (NullReferenceException)
        {
            return new NetOrigin(Top: null, Page: null, Detached: false, NetSource.Unreadable, From: null, Url: null);
        }
        catch (PlaywrightException)
        {
            return request.IsNavigationRequest
                ? new NetOrigin(Top: null, Page: null, Detached: false, NetSource.Frameless, request.RedirectedFrom, Bare(request.Url))
                : new NetOrigin(Top: null, Page: null, Detached: false, NetSource.Unreadable, From: null, Url: null);
        }

        IFrame top = frame;
        while (top.ParentFrame is { } parent)
        {
            top = parent;
        }

        return new NetOrigin(top, frame.Page, top.IsDetached, NetSource.Frame, From: null, Url: null);
    }

    // Where a request comes from (see Origin).
    private enum NetSource
    {
        Frame,
        Frameless,
        Unreadable,
    }

    // What a request tells of where it comes from, read outside the gate (see Origin).
    private readonly record struct NetOrigin(IFrame? Top, IPage? Page, bool Detached, NetSource Source, IRequest? From, string? Url);

    // A network event of the context.
    internal sealed record NetEvent(NetKind Kind, IRequest Request, IResponse? Response, long Generation);

    // The events held for the top frame of a page that is no tab yet; its tab once it has one.
    // Under the gate.
    internal sealed class EarlyNet
    {
        internal List<NetEvent> Events { get; } = [];

        internal Tab? Tab { get; set; }

        // The URL, without its fragment, of the last document request held without a frame.
        internal string? Url { get; set; }

        // True once the hold went before it had a tab: the later events of its requests are
        // counted and dropped.
        internal bool Gone { get; set; }
    }
}
