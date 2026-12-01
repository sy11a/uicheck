using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Park;
using Xunit;

namespace Uicheck.Core.Tests.Host;

// The last URL of a session follows the navigations of its page, except a change within the document that only drops
// the query of the URL the document was loaded with: a reopen needs that URL with its query.
public sealed class HostSessionNoteUrlTests : IDisposable
{
    private const string Loaded = "http://lab.example/page?id=42";

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    // A session of a host that never ran: nothing is written until an answer spills.
    private HostSession Session()
    {
        HostContext context = new(new HostPaths(_temp.Path, "lab"), new HostOptions(), processId: 1, new FixedTimeProvider());
        return new HostSession("s", new AnswerWriter(Path.Combine(_temp.Path, "out", "s")), context);
    }

    private HostSession Loaded42()
    {
        HostSession session = Session();
        session.NoteUrl(new Uri(Loaded), newDocument: true);
        Assert.Equal(new Uri(Loaded), session.LastUrl);
        return session;
    }

    [Fact]
    public void NoteUrl_FirstUrl_IsTheLastUrl()
    {
        HostSession session = Session();

        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: false);

        Assert.Equal(new Uri("http://lab.example/page"), session.LastUrl);
    }

    [Fact]
    public void NoteUrl_QueryDroppedInPlace_KeepsTheUrlWithTheQuery()
    {
        HostSession session = Loaded42();

        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: false);

        Assert.Equal(Loaded, session.LastUrl!.AbsoluteUri);
    }

    [Fact]
    public void NoteUrl_QueryDroppedInPlaceTwice_StillKeepsTheUrlWithTheQuery()
    {
        HostSession session = Loaded42();

        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: false);
        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: false);

        Assert.Equal(Loaded, session.LastUrl!.AbsoluteUri);
    }

    [Fact]
    public void NoteUrl_NewDocumentOnTheBarePath_ReplacesIt()
    {
        HostSession session = Loaded42();

        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: true);

        Assert.Equal("http://lab.example/page", session.LastUrl!.AbsoluteUri);
    }

    [Fact]
    public void NoteUrl_NewDocumentOnTheBarePathAfterAnInPlaceDrop_ReplacesIt()
    {
        HostSession session = Loaded42();
        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: false);

        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: true);

        Assert.Equal("http://lab.example/page", session.LastUrl!.AbsoluteUri);
    }

    [Theory]
    // another path, in place or as a new document
    [InlineData("http://lab.example/other", false)]
    [InlineData("http://lab.example/other", true)]
    // a query changed in place to another one
    [InlineData("http://lab.example/page?id=43", false)]
    // the query dropped in place but a fragment kept
    [InlineData("http://lab.example/page#top", false)]
    // another origin with the same path
    [InlineData("http://other.example/page", false)]
    [InlineData("https://lab.example/page", false)]
    [InlineData("http://lab.example:8080/page", false)]
    public void NoteUrl_NotOnlyTheQueryDropped_ReplacesIt(string target, bool newDocument)
    {
        HostSession session = Loaded42();

        session.NoteUrl(new Uri(target), newDocument);

        Assert.Equal(new Uri(target).AbsoluteUri, session.LastUrl!.AbsoluteUri);
    }

    [Fact]
    public void NoteUrl_LastUrlHasNoQuery_ChangeInPlaceReplacesIt()
    {
        HostSession session = Session();
        session.NoteUrl(new Uri("http://lab.example/page#top"), newDocument: true);

        session.NoteUrl(new Uri("http://lab.example/page"), newDocument: false);

        Assert.Equal("http://lab.example/page", session.LastUrl!.AbsoluteUri);
    }

    [Fact]
    public void NoteUrl_Null_Throws()
    {
        HostSession session = Session();

        _ = Assert.Throws<ArgumentNullException>(() => session.NoteUrl(null!, newDocument: true));
    }
}
