namespace Uicheck.Core.Host;

/// <summary>
/// The navigation of an open on one tab, as the native dialogs of the session see it: a
/// <c>beforeunload</c> of that tab is accepted while it lasts, unless the user armed an answer.
/// The dialog comes on the thread of the events of the browser and the open reads the leave
/// after its navigation: each flag is written once under the gate of the dialogs and read
/// with a fence.
/// </summary>
internal sealed class DialogLeave : IDisposable
{
    private readonly SessionDialogs _dialogs;

    // Not zero once a beforeunload of the tab was accepted: the page was left.
    private int _left;

    // Not zero once a beforeunload of the tab was dismissed by the arm of the user: the page stays.
    private int _kept;

    /// <summary>
    /// Starts the leave of a tab.
    /// </summary>
    /// <param name="dialogs">The dialogs of the session.</param>
    /// <param name="tab">The name of the tab.</param>
    internal DialogLeave(SessionDialogs dialogs, string tab)
    {
        _dialogs = dialogs;
        Tab = tab;
    }

    /// <summary>
    /// The name of the tab the open navigates.
    /// </summary>
    internal string Tab { get; }

    /// <summary>
    /// True once a <c>beforeunload</c> of the tab was accepted: the page with its unsaved
    /// changes was left.
    /// </summary>
    internal bool Left => Volatile.Read(ref _left) is not 0;

    /// <summary>
    /// True once the arm of the user dismissed a <c>beforeunload</c> of the tab: the page stays.
    /// </summary>
    internal bool Kept => Volatile.Read(ref _kept) is not 0;

    /// <summary>
    /// Ends the leave.
    /// </summary>
    public void Dispose() => _dialogs.EndLeave(this);

    /// <summary>
    /// Notes the answer a <c>beforeunload</c> of the tab got.
    /// </summary>
    /// <param name="left">True when it was accepted, false when it was dismissed.</param>
    internal void Note(bool left)
    {
        if (left)
        {
            Volatile.Write(ref _left, 1);
        }
        else
        {
            Volatile.Write(ref _kept, 1);
        }
    }
}
