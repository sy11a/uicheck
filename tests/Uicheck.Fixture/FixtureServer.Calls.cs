namespace Uicheck.Fixture;

// The calls lab: a page whose main thread stops answering for a while after a click, and requests whose answer the page
// never reads. Its pages are served by CallsLab.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The page of the calls lab: #who shows "calls", #done shows "no" until the answer of #read was read. The buttons:
    /// #stall keeps the main thread of the page busy for CallsStall, 300 ms after the click, so the click itself ends
    /// first; #read asks CallsPingPath?n=read and reads its answer, then #done shows "yes"; #unread asks
    /// CallsPingPath?n=unread and never reads its answer; #unread4 asks CallsPingPath?n=u1 to ?n=u4 at once and never
    /// reads their answers; #late asks CallsLatePath?n=late and reads its answer, then #late-done shows "yes"; #appear
    /// adds p#late-el ("late") after CallsAppearAfter and keeps the main thread busy for CallsAppearStall in the same
    /// task, so the element is there while the page answers nobody. The page keeps every answer it never reads, so none
    /// of them goes away with the garbage.
    /// </summary>
    public const string CallsPath = "/__calls";

    /// <summary>
    /// A JSON request of the calls lab: {"pong":"&lt;n&gt;"} (letters and digits, at most 16, else "x"), with its
    /// length.
    /// </summary>
    public const string CallsPingPath = CallsPath + "/ping";

    /// <summary>
    /// A JSON request of the calls lab whose body comes late: the head at once, the body {"pong":"&lt;n&gt;"} (as the
    /// ping names it) CallsLateBody later, with its length.
    /// </summary>
    public const string CallsLatePath = CallsPath + "/late";

    /// <summary>
    /// The time the body of CallsLatePath comes after its head: within the bound of a call into the page (10 s), and
    /// past the wait of one size before (1 s).
    /// </summary>
    public static readonly TimeSpan CallsLateBody = TimeSpan.FromMilliseconds(2500);

    /// <summary>
    /// The time after a click on #appear at which p#late-el is added and the main thread stops answering.
    /// </summary>
    public static readonly TimeSpan CallsAppearAfter = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// The time #appear keeps the main thread busy: longer than the wait of an element (5 s) and the count after it
    /// (2 s) together.
    /// </summary>
    public static readonly TimeSpan CallsAppearStall = TimeSpan.FromSeconds(12);

    /// <summary>
    /// The time #stall keeps the main thread of the calls page busy: longer than the bound of a call into the page
    /// (10 s), so a command on the page meets the bound before the page answers again.
    /// </summary>
    public static readonly TimeSpan CallsStall = TimeSpan.FromSeconds(14);
}
