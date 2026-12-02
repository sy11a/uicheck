using Uicheck.Core.Output;
using Uicheck.Core.Park;
using Uicheck.Core.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Park;

// The reader of the notes of the tabs at the end of an answer: a note is taken off only when the whole rest of the
// line after its "; " is one note, read from the end. Page text is always quoted with its quotes escaped, so a page can
// never make its text end the line as a note; the plan, check and park readers read the answer of the command alone.
public sealed class TabNoteReaderTests
{
    private const string Url = "http://127.0.0.1:5000/__tabs/child";

    // Each note the browser commands write is taken off the end of the answer.
    [Theory]
    [InlineData("; opened tab t2 " + Url)]
    [InlineData("; opened tab t2 " + Url + " loading")]
    [InlineData("; opened tab t12 about:blank")]
    [InlineData("; opened tab t2 p\"data:\"")]
    [InlineData("; opened tab t2 p\"http://other.example\"/x/y")]
    [InlineData("; opened tab t2 p\"http://other.example\"p\"/a%20b\"")]
    [InlineData("; opened tab t2 http://127.0.0.1:5000p\"/a%20b\" loading")]
    [InlineData("; opened tab t2 p\"http://e\\\"x.example\"/x")]
    [InlineData("; opened tab t2 p\"\"")]
    [InlineData("; closed tab t3")]
    [InlineData("; closed tab t3 (crashed)")]
    [InlineData("; closed tab t3 (cap)")]
    [InlineData("; closed tab t3 (unfollowed)")]
    [InlineData("; 1 other tab lost")]
    [InlineData("; 2 other tabs lost")]
    [InlineData("; 1 new tab closed (cap)")]
    [InlineData("; 3 new tabs closed (cap)")]
    [InlineData("; +5 more tab notes: tabs")]
    public void Without_EachNoteForm_IsTakenOff(string note)
    {
        Assert.Equal("clicked css:#open", TabNoteReader.Without("clicked css:#open" + note));
        Assert.Equal("p\"main\"", TabNoteReader.Without("p\"main\"" + note));
    }

    // Many notes in a row are all taken off, the answer of the command stays whole with its own "; ".
    [Fact]
    public void Without_ManyNotes_AreAllTakenOff_TheOwnAnswerStays()
    {
        const string Own = "1 match: GET /__tabs/ping 200 2 B; GET /x 200 1 B";
        const string line = Own + "; opened tab t2 " + Url + "; closed tab t2 (cap); opened tab t9 " + Url + " loading"
            + "; 2 new tabs closed (cap); +5 more tab notes: tabs; 1 other tab lost";

        Assert.Equal(Own, TabNoteReader.Without(line));
    }

    // A line without notes, and the answers of the tab commands themselves, stay as they are: their "; " parts are no
    // note.
    [Theory]
    [InlineData("clicked css:#open")]
    [InlineData("")]
    [InlineData("closed tab t2; current t1")]
    [InlineData("closed tab t2; no current tab: open tabs t1 t3, switch with tab <n>")]
    [InlineData("tab t2 closed: open tabs t1 t3, switch with tab <n>")]
    [InlineData("2 tabs, current t2: t1 " + Url + "; t2 " + Url)]
    [InlineData("new tab t2: opened " + Url)]
    [InlineData("switched to t2 " + Url)]
    public void Without_AnAnswerWithoutNotes_StaysWhole(string line) => Assert.Equal(line, TabNoteReader.Without(line));

    // The rest of the line after the last "; " must be one note whole: anything more or less is no note, and the
    // notes before it stay too (the reader goes from the end and stops at the first part that is no note).
    [Theory]
    [InlineData("a; opened tab t2 " + Url + " extra")]
    [InlineData("a; opened tab t2 " + Url + " loading more")]
    [InlineData("a; opened tab t2")]
    [InlineData("a; opened tab t2 ")]
    [InlineData("a; opened tab tx " + Url)]
    [InlineData("a; opened tab t2  " + Url)]
    [InlineData("a; opened tab t2 p\"a\"p\"b\"p\"c\"")]
    [InlineData("a; opened tab t2 p\"open")]
    [InlineData("a; closed tab t3 (gone)")]
    [InlineData("a; closed tab t3 (cap) x")]
    [InlineData("a; closed tab t")]
    [InlineData("a; closed tab 3")]
    [InlineData("a; two other tabs lost")]
    [InlineData("a; 2 other tabs lost!")]
    [InlineData("a; +x more tab notes: tabs")]
    [InlineData("a; 2 new tabs closed")]
    [InlineData("a; opened tab t2 " + Url + ";")]
    [InlineData("a;opened tab t2 " + Url)]
    public void Without_ARestThatIsNotOneWholeNote_StaysWhole(string line) => Assert.Equal(line, TabNoteReader.Without(line));

    // A note in front of something that is no note stays: only the end of the line is read.
    [Fact]
    public void Without_ANoteBeforeTheEnd_StaysWhenTheEndIsNoNote()
    {
        const string line = "a; closed tab t3; not a note";

        Assert.Equal(line, TabNoteReader.Without(line));
    }

    // Page text that imitates a note inside its quote is never taken for one: the quote of the page is escaped, so the
    // rest of the line after a "; " inside it always ends with the closing quote of the page, which no note holds.
    [Theory]
    [InlineData("x\"; opened tab t9 http://evil")]
    [InlineData("x; opened tab t9 http://evil")]
    [InlineData("; opened tab t9 http://evil")]
    [InlineData("x; closed tab t1")]
    [InlineData("x; closed tab t1 (cap)")]
    [InlineData("x; 3 other tabs lost")]
    [InlineData("x; +2 more tab notes: tabs")]
    [InlineData("x; opened tab t9 p")]
    [InlineData("x; opened tab t9 p\"evil")]
    [InlineData("x; opened tab t9 p\"evil\"")]
    [InlineData("x; opened tab t9 http://evil\\")]
    [InlineData("x; opened tab t9 http://evil\" loading")]
    public void Without_PageTextThatImitatesANote_IsNeverTakenForOne(string value)
    {
        string get = PageText.Quote(value);
        string act = "clicked css:#a; 1 match: GET /x 200 1 B name=" + get;

        Assert.Equal(get, TabNoteReader.Without(get));
        Assert.Equal(act, TabNoteReader.Without(act));
        Assert.Equal(get, TabNoteReader.Without(get + "; closed tab t2"));
        Assert.Equal(get, AnswerReading.Own(get, out bool restarted));
        Assert.False(restarted);
    }

    // A quote of page text that is cut ends with the count of the rest inside the quote: the same holds.
    [Fact]
    public void Without_ACutQuoteThatImitatesANote_IsNeverTakenForOne()
    {
        string get = PageText.Quote("a; opened tab t9 http://evil" + new string('x', 200));

        Assert.EndsWith(")\"", get, StringComparison.Ordinal);
        Assert.Equal(get, TabNoteReader.Without(get));
    }

    // The text of the agent itself is not quoted in an answer (an address it typed): an address that ends like a note
    // is taken for one, as for any answer whose own text ends like a note. Only page text is protected; the stripped
    // answer is the answer of the command, shorter, and never longer than the line.
    [Fact]
    public void Without_AnOwnTextThatEndsLikeANote_IsTakenOffAsANote()
    {
        Assert.Equal("clicked x", TabNoteReader.Without("clicked x; closed tab t3"));
        Assert.Equal("clicked x", TabNoteReader.Without("clicked x; closed tab t3; opened tab t4 " + Url));
    }

    // The answer of the command itself: without the head of a restart and without the notes at its end.
    [Theory]
    [InlineData("page restarted: reopened " + Url + ", marks lost; p\"main\"; 2 other tabs lost", "p\"main\"", true)]
    [InlineData("browser restarted: reopened " + Url + ", marks lost; p\"main\"; 1 other tab lost; closed tab t3", "p\"main\"", true)]
    [InlineData("p\"main\"; opened tab t2 " + Url, "p\"main\"", false)]
    [InlineData("p\"main\"", "p\"main\"", false)]
    public void Own_TakesOffTheHeadOfARestartAndTheNotes(string line, string own, bool restarted)
    {
        Assert.Equal(own, AnswerReading.Own(line, out bool wasRestarted));
        Assert.Equal(restarted, wasRestarted);
    }
}
