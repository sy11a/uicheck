using Uicheck.Core.Browser;

namespace Uicheck.Core.Tests.Browser;

// The most time a frame lookup takes, as the tests of its end see it. The lookup waits the wait of an address; the pass
// that crosses its end has at least 1 s for each frame of the page (the frames of the page hold the main frame too),
// never less than 1 s and never more than the bound of a call of the page. A slack for a loaded machine comes on top.
internal static class FrameLookupWindow
{
    // The time a pass gets for one frame of the page, and the least time of a pass.
    private static readonly TimeSpan _frame = TimeSpan.FromSeconds(1);

    // The slack on top of the most time, for a loaded machine.
    private static readonly TimeSpan _slack = TimeSpan.FromSeconds(1.5);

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

        return AddressResolver.ElementWait + pass + _slack;
    }
}
