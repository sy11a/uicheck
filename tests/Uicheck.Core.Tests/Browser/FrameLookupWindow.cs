using Uicheck.Core.Browser;

namespace Uicheck.Core.Tests.Browser;

// The time a frame lookup that decides at the end of its wait takes on the virtual clock of the tests (LookupClock): no
// less than the wait of an address, and no more than that wait and the pass that crosses its end, which has at least 1 s
// for each frame of the page (the frames of the page hold the main frame too), never less than 1 s and never more than
// the bound of a call of the page. The clock moves only by the timers of the lookup and of its fakes, so no slack for a
// loaded machine is needed.
internal static class FrameLookupWindow
{
    // The time a pass gets for one frame of the page, and the least time of a pass.
    private static readonly TimeSpan _frame = TimeSpan.FromSeconds(1);

    // The least time a lookup that waited out its wait takes.
    internal static TimeSpan Least => AddressResolver.ElementWait;

    // The most time a lookup on a page of the number of frames given (the main frame counted) takes.
    internal static TimeSpan Of(int frames)
    {
        TimeSpan pass = _frame * frames;
        if (pass < _frame)
        {
            pass = _frame;
        }
        else if (pass > PageCall.Bound)
        {
            pass = PageCall.Bound;
        }

        return AddressResolver.ElementWait + pass;
    }
}
