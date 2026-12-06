using System.Globalization;
using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Uicheck.Core.Output;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The lookup of frame #x when the frame that holds its frame element loads another document of the origin of the page
// between its query and the check after it, without a browser. The main frame holds the holder; the holder holds the
// frame element #x, whose frame is a third frame of the page. The check of the holder answers as the engine does: the
// document of the holder is on the origin of the page, a seal marks the document as it is, and a later check with the
// seal finds its mark only in that document. A holder that loads another document at every query gives no match: no
// element of a document the checks did not both see counts, so the wait ends in no frame and the tab stays at its top. A
// holder that keeps its document gives the frame at once. The lookup runs on a virtual clock (LookupClock).
public sealed class FrameLookupSealTests
{
    private const string Base = "http://h.example/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The holder loads another document at every query of its frame elements: no pass counts its match. No frame, exit
    // 1, once the wait is over; the tab stays at its top; the check after a query asked for the mark of the seal and
    // found none.
    [Fact]
    public async Task Switch_AHolderThatLoadsAnotherDocumentBetweenItsQueryAndTheCheckAfter_CountsNoMatchAsync()
    {
        LookupClock clock = new();
        Holder holder = new() { Swaps = true };
        TabList tabs = Started(holder);

        string outcome = await SwitchAsync(tabs, clock);

        Assert.Equal("no frame #x exit " + ExitCode.CheckFalse, outcome);
        Assert.Null(tabs.FrameOf(tabs.Current!));
        Assert.True(holder.Queries > 1, holder.Queries.ToString(CultureInfo.InvariantCulture));
        Assert.True(holder.HeldMisses >= holder.Queries, holder.HeldMisses.ToString(CultureInfo.InvariantCulture));
    }

    // The holder keeps its document: the frame of #x is found by the first pass and made current, exit 0.
    [Fact]
    public async Task Switch_AHolderThatKeepsItsDocument_GivesTheFrameAsync()
    {
        LookupClock clock = new();
        Holder holder = new() { Swaps = false };
        TabList tabs = Started(holder);

        string outcome = await SwitchAsync(tabs, clock);

        Assert.Equal("frame #x p\"http://h.example\"/inner exit " + ExitCode.Ok, outcome);
        Assert.NotNull(tabs.FrameOf(tabs.Current!));
        Assert.Equal(0, holder.HeldMisses);
    }

    // A list of the tabs of a fake context with its first page adopted as the current one: the main frame holds the
    // holder, the holder holds #x, and the frame of #x is the third frame of the page.
    private static TabList Started(Holder holder)
    {
        FakeContext context = FakeContext.Make();
        TabList tabs = new(new TabHooks());
        tabs.Watch(context.Context);
        FakePage page = FakePage.Make(Base + "main");
        _ = page.Frame.Set("Url", Base + "main").On("Locator", () => Query([]));
        _ = tabs.Adopt(page.Page, current: true);

        (IFrame holderFrame, FakeBag holderBag) = FakeBag.Make<IFrame>();
        (IFrame inner, FakeBag innerBag) = FakeBag.Make<IFrame>();
        _ = holderBag.Set("Page", page.Page).Set("ParentFrame", page.Frame.Self).Set("Url", Base + "holder").Set("IsDetached", value: false)
            .On("WaitForLoadStateAsync", () => Task.CompletedTask)
            .OnCall("Locator", args => holder.Locator((string)args[0]!, inner));
        _ = innerBag.Set("Page", page.Page).Set("ParentFrame", holderFrame).Set("Url", Base + "inner").Set("IsDetached", value: false)
            .On("WaitForLoadStateAsync", () => Task.CompletedTask)
            .OnCall("Locator", args => (string)args[0]! switch
            {
                FrameReach.NotReached => Counted(0),
                string selector when selector == FrameReach.Reached || SealWords.IsSeal(selector) => Counted(1),
                _ => Query([]),
            });
        page.Frames = [(IFrame)page.Frame.Self, holderFrame, inner];
        return tabs;
    }

    // A locator whose query answers the elements given at once.
    private static ILocator Query(IReadOnlyList<IElementHandle> elements)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("ElementHandlesAsync", () => Task.FromResult(elements));
        return locator;
    }

    // A locator whose count is the one given, at once.
    private static ILocator Counted(int count)
    {
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.On("CountAsync", () => Task.FromResult(count));
        return locator;
    }

    // A frame element whose frame is the one given; its let-go ends at once.
    private static IElementHandle Element(IFrame content)
    {
        (IElementHandle element, FakeBag bag) = FakeBag.Make<IElementHandle>();
        _ = bag.On("ContentFrameAsync", () => Task.FromResult<IFrame?>(content)).On("DisposeAsync", () => ValueTask.CompletedTask);
        return element;
    }

    // The outcome of frame #x in the current tab: its line and exit, or "timeout".
    private static async Task<string> SwitchAsync(TabList tabs, LookupClock clock)
    {
        string outcome = await clock.RunAsync(
            async () =>
            {
                try
                {
                    Answer answer = await FrameCommand.SwitchAsync(tabs, tabs.Current!, "#x", layer: null, profile: null, clock, Ct);
                    return answer.Line + " exit " + answer.Code;
                }
                catch (TimeoutException)
                {
                    return "timeout";
                }
            },
            Ct);
        return outcome;
    }

    // The frame that holds #x, as the engine of the check sees it: its document (a number; a new document is the next
    // number), the marks each document holds, and whether a query of its frame elements loads another document before it
    // answers. It counts the queries and the checks with a seal that found no mark.
    private sealed class Holder
    {
        private readonly Lock _gate = new();
        private readonly HashSet<(int Document, string Mark)> _marks = [];
        private int _document;
        private int _queries;
        private int _heldMisses;

        public bool Swaps { get; init; }

        public int Queries => Volatile.Read(ref _queries);

        public int HeldMisses => Volatile.Read(ref _heldMisses);

        public ILocator Locator(string selector, IFrame inner)
        {
            if (string.Equals(selector, FrameReach.Reached, StringComparison.Ordinal))
            {
                return Counted(1);
            }

            if (string.Equals(selector, FrameReach.NotReached, StringComparison.Ordinal))
            {
                return Counted(0);
            }

            if (SealWords.IsMark(selector))
            {
                (ILocator marking, FakeBag bag) = FakeBag.Make<ILocator>();
                _ = bag.On("CountAsync", () => Task.FromResult(Mark(SealWords.Mark(selector))));
                return marking;
            }

            if (SealWords.IsHeld(selector))
            {
                (ILocator holding, FakeBag bag) = FakeBag.Make<ILocator>();
                _ = bag.On("CountAsync", () => Task.FromResult(Holds(selector)));
                return holding;
            }

            (ILocator query, FakeBag queried) = FakeBag.Make<ILocator>();
            _ = queried.On("ElementHandlesAsync", () =>
            {
                _ = Interlocked.Increment(ref _queries);
                if (Swaps)
                {
                    lock (_gate)
                    {
                        _document++;
                    }
                }

                return Task.FromResult<IReadOnlyList<IElementHandle>>([Element(inner)]);
            });
            return query;
        }

        private int Mark(string mark)
        {
            lock (_gate)
            {
                _ = _marks.Add((_document, mark));
                return 1;
            }
        }

        private int Holds(string selector)
        {
            string mark = selector[(FrameReach.Engine + "=held-").Length..];
            lock (_gate)
            {
                if (_marks.Contains((_document, mark)))
                {
                    return 1;
                }
            }

            _ = Interlocked.Increment(ref _heldMisses);
            return 0;
        }
    }
}
