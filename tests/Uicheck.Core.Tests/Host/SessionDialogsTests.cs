using Uicheck.Core.Host;
using Xunit;

namespace Uicheck.Core.Tests.Host;

// The native dialogs of one session: the arm of the next one (one at a time, a new one replaces the old, the dialog it
// answers uses it up, a disarm takes it away), and the dialogs that came since the last answer, taken once, the ones
// past the most kept counted.
public sealed class SessionDialogsTests
{
    private static readonly DialogArm _accept = new(Accept: true, Text: null);
    private static readonly DialogArm _dismiss = new(Accept: false, Text: null);

    [Fact]
    public void Armed_NoArmSet_IsNull() => Assert.Null(new SessionDialogs().Armed);

    [Fact]
    public void Arm_ArmsTheNextDialog_AndReturnsTheArmItReplaced()
    {
        SessionDialogs dialogs = new();

        Assert.Null(dialogs.Arm(_accept));
        Assert.Same(_accept, dialogs.Armed);
        Assert.Same(_accept, dialogs.Arm(_dismiss));
        Assert.Same(_dismiss, dialogs.Armed);
    }

    [Fact]
    public void Disarm_TakesTheArmAway()
    {
        SessionDialogs dialogs = new();
        dialogs.Disarm();
        Assert.Null(dialogs.Armed);

        _ = dialogs.Arm(_accept);
        dialogs.Disarm();

        Assert.Null(dialogs.Armed);
    }

    // A dialog is answered at once: with the arm when one is set, and the arm is used up by it.
    [Fact]
    public void Came_AnArmAnswers_IsUsedUp_AndTheNoteSaysAcceptedArmed()
    {
        SessionDialogs dialogs = new();
        _ = dialogs.Arm(_accept);

        DialogArm? answer = dialogs.Came("confirm", "t2", "p\"Sure?\"");

        Assert.Same(_accept, answer);
        Assert.Null(dialogs.Armed);
        DialogNote note = Assert.Single(dialogs.TakeNotes().Notes);
        Assert.Equal(
            ("confirm", "t2", "p\"Sure?\"", true, true),
            (note.Type, note.Tab, note.Message, note.Accepted, note.Armed));
    }

    // A dismissal answers the dialog as well: the note says dismissed, armed all the same.
    [Fact]
    public void Came_AnArmOfDismiss_Answers_AndTheNoteSaysDismissedArmed()
    {
        SessionDialogs dialogs = new();
        _ = dialogs.Arm(_dismiss);

        DialogArm? answer = dialogs.Came("alert", "t1", "p\"hey\"");

        Assert.Same(_dismiss, answer);
        Assert.Null(dialogs.Armed);
        DialogNote note = Assert.Single(dialogs.TakeNotes().Notes);
        Assert.Equal(
            ("alert", "t1", "p\"hey\"", false, true),
            (note.Type, note.Tab, note.Message, note.Accepted, note.Armed));
    }

    // Without an arm the dialog is dismissed, and the note says so.
    [Fact]
    public void Came_NoArm_IsDismissedUnarmed()
    {
        SessionDialogs dialogs = new();

        Assert.Null(dialogs.Came("prompt", "t3", "p\"your name?\""));

        DialogNote note = Assert.Single(dialogs.TakeNotes().Notes);
        Assert.Equal(
            ("prompt", "t3", "p\"your name?\"", false, false),
            (note.Type, note.Tab, note.Message, note.Accepted, note.Armed));
    }

    // The notes come once: the next answer says none, and the count of the past ones is cleared with them.
    [Fact]
    public void TakeNotes_TheNotesComeOnce_AndTheCountIsCleared()
    {
        SessionDialogs dialogs = new();
        _ = dialogs.Came("confirm", "t1", "p\"a\"");
        _ = dialogs.Came("alert", "t2", "p\"b\"");

        (IReadOnlyList<DialogNote> notes, int dropped) = dialogs.TakeNotes();
        Assert.Equal(2, notes.Count);
        Assert.Equal(0, dropped);
        Assert.Equal(("t1", "t2"), (notes[0].Tab, notes[1].Tab));

        (notes, dropped) = dialogs.TakeNotes();
        Assert.Empty(notes);
        Assert.Equal(0, dropped);
    }

    // Past the most kept a dialog is counted, not kept: the notes hold the first ones, and the count the rest; the
    // count is taken with the notes and starts again.
    [Fact]
    public void TakeNotes_PastTheMostKept_TheRestIsCountedNotKept()
    {
        SessionDialogs dialogs = new();
        for (int came = 0; came < SessionDialogs.MaxKept + 2; came++)
        {
            Assert.Null(dialogs.Came("alert", "t1", "p\"x\""));
        }

        (IReadOnlyList<DialogNote> notes, int dropped) = dialogs.TakeNotes();
        Assert.Equal(SessionDialogs.MaxKept, notes.Count);
        Assert.Equal(2, dropped);

        (_, dropped) = dialogs.TakeNotes();
        Assert.Equal(0, dropped);
    }
}
