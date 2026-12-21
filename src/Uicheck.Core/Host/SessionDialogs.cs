namespace Uicheck.Core.Host;

/// <summary>
/// The native dialogs of the pages of one session (<c>alert</c>, <c>confirm</c>, <c>prompt</c>,
/// <c>beforeunload</c>): the arm the next dialog of any tab is answered with, and the dialogs
/// that came since the last answer. A dialog is answered at once, by the arm when one is set
/// (the arm is used up by it) and dismissed otherwise, and the next answer of the session says
/// it. The events of the pages come on the thread of the events of the browser, beside the
/// commands: every read and write is one short hold of the gate. While an open navigates a
/// tab, a <c>beforeunload</c> of that tab with no arm set is accepted (see <see cref="Leave"/>).
/// </summary>
internal sealed class SessionDialogs
{
    /// <summary>
    /// The most dialogs kept between two answers; the rest are counted.
    /// </summary>
    internal const int MaxKept = 16;

    // The answer of a beforeunload the open's own navigation raised.
    private static readonly DialogArm _leaving = new(Accept: true, Text: null);

    private readonly Lock _gate = new();
    private readonly List<DialogNote> _notes = [];
    private DialogArm? _arm;
    private DialogLeave? _leave;
    private int _dropped;

    /// <summary>
    /// The arm the next dialog is answered with; null when none is set.
    /// </summary>
    internal DialogArm? Armed
    {
        get
        {
            lock (_gate)
            {
                return _arm;
            }
        }
    }

    /// <summary>
    /// Sets the arm of the next dialog: it replaces the arm set before.
    /// </summary>
    /// <param name="arm">The arm.</param>
    /// <returns>The arm it replaced; null when none was set.</returns>
    internal DialogArm? Arm(DialogArm arm)
    {
        ArgumentNullException.ThrowIfNull(arm);
        lock (_gate)
        {
            DialogArm? old = _arm;
            _arm = arm;
            return old;
        }
    }

    /// <summary>
    /// Takes the arm away, with no dialog answered by it.
    /// </summary>
    internal void Disarm()
    {
        lock (_gate)
        {
            _arm = null;
        }
    }

    /// <summary>
    /// Starts the navigation of an open on a tab: until the leave is disposed, a
    /// <c>beforeunload</c> of that tab is accepted when no arm is set (the arm of the user wins,
    /// and is used up as always). Only one leave is set at a time; a new one replaces the old.
    /// </summary>
    /// <param name="tab">The name of the tab the open navigates.</param>
    /// <returns>The leave: it tells what the <c>beforeunload</c> of the tab got, and its disposal
    /// ends it.</returns>
    internal DialogLeave Leave(string tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        DialogLeave leave = new(this, tab);
        lock (_gate)
        {
            _leave = leave;
        }

        return leave;
    }

    /// <summary>
    /// Ends a leave: a <c>beforeunload</c> that comes later is answered as any dialog. A leave
    /// that another replaced already ends nothing.
    /// </summary>
    /// <param name="leave">The leave.</param>
    internal void EndLeave(DialogLeave leave)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_leave, leave))
            {
                _leave = null;
            }
        }
    }

    /// <summary>
    /// A dialog came: the arm, when one is set, answers it and is used up; the dialog is kept
    /// for the next answer (past <see cref="MaxKept"/> it is counted).
    /// </summary>
    /// <param name="type">The type of the dialog, a word of the browser.</param>
    /// <param name="tab">The name of the tab of the page of the dialog.</param>
    /// <param name="message">The message of the dialog, quoted as page text.</param>
    /// <returns>The arm that answers the dialog; null when it is dismissed.</returns>
    internal DialogArm? Came(string type, string tab, string message)
    {
        lock (_gate)
        {
            DialogArm? arm = _arm;
            DialogLeave? leave = string.Equals(type, "beforeunload", StringComparison.Ordinal)
                && _leave is { } open && string.Equals(open.Tab, tab, StringComparison.Ordinal)
                ? open
                : null;
            if (arm is null && leave is not null)
            {
                // The open's own navigation leaves the page: the open accepts it and says so in
                // its answer, so the dialog is not kept as a note.
                leave.Note(left: true);
                return _leaving;
            }

            _arm = null;
            leave?.Note(left: arm is { Accept: true });
            DialogNote note = new(type, tab, message, Accepted: arm is { Accept: true }, Armed: arm is not null);
            if (_notes.Count >= MaxKept)
            {
                _dropped++;
            }
            else
            {
                _notes.Add(note);
            }

            return arm;
        }
    }

    /// <summary>
    /// The dialogs since the last answer, taken once, with the count of the ones past the most
    /// kept.
    /// </summary>
    /// <returns>The dialogs in the order they came, and the count of the dialogs not kept.</returns>
    internal (IReadOnlyList<DialogNote> Notes, int Dropped) TakeNotes()
    {
        lock (_gate)
        {
            DialogNote[] notes = [.. _notes];
            int dropped = _dropped;
            _notes.Clear();
            _dropped = 0;
            return (notes, dropped);
        }
    }
}
