using System.Globalization;
using Uicheck.Core.Plan;

namespace Uicheck.Core.Check;

// Where each main step of a check runs: its tab and the current frame of that tab, as the steps
// before it set them. A run starts in t1 at top (a fresh session, every tab put at top first).
// open puts the current tab at top; frame <name> sets the current tab's frame; tab <n> makes tab
// n current with the frame it kept (a tab not seen yet is at top); tab new makes a new tab at top
// current; tab close of the current tab leaves no current tab. Whatever the steps cannot tell is
// an unknown of its own ("?" and a number), equal only to itself: the number tab new gives, the
// tab after a switch, an open or a close a step may pass without (an expectation other than exit
// 0), and the frame of every tab an unknown tab could be once a frame was set in it.
internal static class CheckScope
{
    // The tab a run starts in.
    private const string FirstTab = "t1";

    // The mark of a part of a scope the steps cannot tell.
    private const char Unknown = '?';

    // The scope of every main step, in the order of the steps given (pre, then steps).
    internal static IReadOnlyList<Where> Of(IReadOnlyList<PlanStep> main)
    {
        ArgumentNullException.ThrowIfNull(main);
        Tracker tracker = new();
        List<Where> scopes = [];
        foreach (PlanStep step in main)
        {
            scopes.Add(tracker.Current);
            tracker.Step(step);
        }

        return scopes;
    }

    // The scope of every main step of a check (pre, then steps) as the fact index keeps it: null
    // for a step that reads in t1 at top, where every run starts, or that reads no tab. The text
    // goes through unfill when one is given (the values of this run back to their placeholders),
    // so a frame named by a placeholder keeps its key from run to run. An unknown tab or frame is
    // the check's own: the check id goes before it as the file wrote it, never unfilled, so it
    // never meets the fact of another check.
    internal static IReadOnlyList<string?> OfFacts(CompiledCheck check, Func<string, string>? unfill = null)
    {
        ArgumentNullException.ThrowIfNull(check);
        List<PlanStep> main = [.. check.Plan.Pre, .. check.Plan.Steps];
        IReadOnlyList<Where> scopes = Of(main);
        List<string?> facts = [];
        for (int index = 0; index < main.Count; index++)
        {
            string? scope = scopes[index].Of(main[index]);
            if (scope is null || scopes[index].IsFirst(main[index]))
            {
                facts.Add(null);
                continue;
            }

            string kept = unfill is null ? scope : unfill(scope);
            facts.Add(scope.Contains(Unknown, StringComparison.Ordinal) ? check.Id + " " + kept : kept);
        }

        return facts;
    }

    // Tells whether a step surely did what it says when it passed: its expectation wants exit 0
    // (no expectation of its exit and no compared answer wants exit 0 too).
    private static bool Sure(PlanStep step) =>
        step.Expect.Exit is 0 || (step.Expect.Exit is null && !step.Expect.ComparesAnswer);

    // The scope of a step: its tab and the current frame of that tab.
    internal readonly record struct Where(string Tab, string Frame)
    {
        // The part of the scope a read of the step depends on, as text: the tab and the frame
        // for get and find (their address resolves in the current frame), the tab alone for
        // net, errors and cache (they read the tab whatever its frame); null for any other step.
        internal string? Of(PlanStep step)
        {
            ArgumentNullException.ThrowIfNull(step);
            return step.Command switch
            {
                "get" or "find" => Tab + " " + Frame,
                "net" or "errors" or "cache" => Tab,
                _ => null,
            };
        }

        // Tells whether the part of the scope the step depends on is where a run starts: t1, and
        // top for an address.
        internal bool IsFirst(PlanStep step)
        {
            return string.Equals(Tab, FirstTab, StringComparison.Ordinal)
                && (step.Command is not ("get" or "find") || string.Equals(Frame, FrameWords.Top, StringComparison.Ordinal));
        }
    }

    // The tabs an unknown tab could be: one of Tabs, or with Others any tab not in Tabs.
    private sealed record Could(bool Others, HashSet<string> Tabs)
    {
        // Tells whether the tab could be this one.
        internal bool Holds(string tab) => Others != Tabs.Contains(tab);
    }

    // The scope as the steps so far set it.
    private sealed class Tracker
    {
        // The current frame of every tab and unknown tab seen.
        private readonly Dictionary<string, string> _frames = [with(StringComparer.Ordinal)];

        // The tabs each unknown tab could be.
        private readonly Dictionary<string, Could> _could = [with(StringComparer.Ordinal)];

        // The tabs a passed switch showed were there; a new tab never takes their numbers.
        private readonly HashSet<string> _proven = [with(StringComparer.Ordinal), FirstTab];

        private string _tab = FirstTab;
        private int _unknowns;

        // Tells whether a tab not seen yet may have had a frame set while it was an unknown tab.
        private bool _unseenUnknown;

        internal Tracker() => _frames[FirstTab] = FrameWords.Top;

        internal Where Current => new(_tab, _frames[_tab]);

        // What one step does to the scope.
        internal void Step(PlanStep step)
        {
            switch (step.Command)
            {
                case "open":
                    {
                        Frame(FrameWords.Top, Sure(step));
                        break;
                    }

                case "frame":
                    {
                        Frame(step.Value ?? string.Empty, Sure(step));
                        break;
                    }

                case "tab" when step.Value is TabWords.New:
                    {
                        New(Sure(step));
                        break;
                    }

                case "tab" when step.Value is TabWords.Close:
                    {
                        Close(Name(step.Addr));
                        break;
                    }

                case "tab":
                    {
                        Switch(Name(step.Value), Sure(step));
                        break;
                    }
            }
        }

        // The name of a tab as the steps compare it: t and its number (a plan names no other).
        private string Name(string? word) =>
            TabWords.Number(word) is { } number ? "t" + number.ToString(CultureInfo.InvariantCulture) : Fresh();

        // A new unknown, never equal to another.
        private string Fresh() => Unknown + (++_unknowns).ToString(CultureInfo.InvariantCulture);

        // The tabs a tab could be: itself, or what an unknown tab could be.
        private Could CouldOf(string tab) =>
            _could.TryGetValue(tab, out Could? could) ? could : new Could(Others: false, [with(StringComparer.Ordinal), tab]);

        // Sets the current tab's frame; unsure, the frame is unknown unless it already was that
        // frame. A frame set in an unknown tab may be the frame of any tab it could be.
        private void Frame(string frame, bool sure)
        {
            if (string.Equals(_frames[_tab], frame, StringComparison.Ordinal))
            {
                return;
            }

            _frames[_tab] = sure ? frame : Fresh();
            if (!_could.TryGetValue(_tab, out Could? could))
            {
                return;
            }

            Taint(could);
        }

        // The frame of every tab an unknown tab could be becomes unknown, a tab not seen yet too
        // when it could be any tab but some.
        private void Taint(Could could)
        {
            IEnumerable<string> tabs = could.Others
                ? _frames.Keys.Where(tab => tab[0] is not Unknown && could.Holds(tab))
                : could.Tabs;
            foreach (string tab in tabs.ToList())
            {
                _frames[tab] = Fresh();
            }

            _unseenUnknown |= could.Others;
        }

        // tab <n>: sure, tab n is current with the frame it kept; unsure, the current tab is this
        // one or n, and its frame unknown.
        private void Switch(string tab, bool sure)
        {
            if (string.Equals(tab, _tab, StringComparison.Ordinal))
            {
                return;
            }

            if (!sure)
            {
                Could from = CouldOf(_tab);
                HashSet<string> tabs = [with(StringComparer.Ordinal), .. from.Tabs];
                _ = from.Others ? tabs.Remove(tab) : tabs.Add(tab);
                Become(new Could(from.Others, tabs), Fresh());
                return;
            }

            _tab = tab;
            _ = _proven.Add(tab);
            _ = _frames.TryAdd(tab, _unseenUnknown ? Fresh() : FrameWords.Top);
        }

        // tab new: a new tab at top is current, of a number no tab shown before has; unsure, the
        // current tab is this one or the new one.
        private void New(bool sure)
        {
            if (sure)
            {
                Become(new Could(Others: true, [with(StringComparer.Ordinal), .. _proven]), FrameWords.Top);
                return;
            }

            Could from = CouldOf(_tab);
            HashSet<string> others = [with(StringComparer.Ordinal), .. _proven];
            if (from.Others)
            {
                others.IntersectWith(from.Tabs);
            }
            else
            {
                others.ExceptWith(from.Tabs);
            }

            string frame = string.Equals(_frames[_tab], FrameWords.Top, StringComparison.Ordinal) ? FrameWords.Top : Fresh();
            Become(new Could(Others: true, others), frame);
        }

        // tab close <n>: a close of a tab the current tab could be leaves no current tab, or this
        // one when the close did not run; either way an unknown.
        private void Close(string tab)
        {
            Could could = CouldOf(_tab);
            if (!could.Holds(tab))
            {
                return;
            }

            Become(could, Fresh());
        }

        // Makes an unknown tab current, with what it could be and its frame.
        private void Become(Could could, string frame)
        {
            string tab = Fresh();
            _could[tab] = could;
            _frames[tab] = frame;
            _tab = tab;
        }
    }
}
