namespace Uicheck.Core.Host;

/// <summary>
/// The native dialogs of the pages of one session (<c>alert</c>, <c>confirm</c>, <c>prompt</c>,
/// <c>beforeunload</c>): the arm the next dialog of any tab is answered with, and the dialogs
/// that came since the last answer. A dialog is answered at once, by the arm when one is set
/// (the arm is used up by it) and dismissed otherwise, and the next answer of the session says
/// it. The events of the pages come on the thread of the events of the browser, beside the
/// commands: every read and write is one short hold of the gate.
/// </summary>
internal sealed class SessionDialogs
{
    /// <summary>
    /// The most dialogs kept between two answers; the rest are counted.
    /// </summary>
    internal const int MaxKept = 16;

    private readonly Lock _gate = new();
    private readonly List<DialogNote> _notes = [];
    private DialogArm? _arm;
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
            _arm = null;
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
