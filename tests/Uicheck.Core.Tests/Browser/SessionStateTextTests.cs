using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Uicheck.Core.Tests.Output;
using Uicheck.Core.Tests.Plan;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The text of the state of the login a session remembers: the one of the file as the last open from the file read it.
// An open that carries the state of the context it replaces keeps that record. The browser of the host and its contexts
// are fakes.
public sealed class SessionStateTextTests : IDisposable
{
    private const string Saved = "{\"cookies\":[],\"origins\":[]}";

    private static readonly SiteProfile _profile = new()
    {
        Name = "lab",
        BaseUrl = new Uri("http://h.example/"),
        LoginProbe = new SiteLoginProbe { Url = new Uri("http://h.example/__login/home"), Selector = "#signed-in" },
    };

    private readonly TempDirectory _temp = new();
    private readonly IHostBrowser _host;
    private readonly HostPaths _paths;
    private readonly HostSession _session;

    public SessionStateTextTests()
    {
        _host = FakeHostBrowser.Make(() =>
        {
            FakeContext context = FakeContext.Make();
            context.NewPages = () => FakePage.Make("about:blank");
            return context.Context;
        });
        _ = Directory.CreateDirectory(_temp.Path);
        _paths = new HostPaths(_temp.Path, "lab");
        HostContext context = new(_paths, new HostOptions { Profile = _profile }, processId: 1, new FrozenClock());
        _session = new HostSession("s", new AnswerWriter(Path.Combine(_temp.Path, "out", "s")), context);
    }

    public void Dispose()
    {
        _host.Dispose();
        _temp.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Open_RecordsTheTextOfTheFileAsTheOpenReadItAsync()
    {
        Assert.True(StorageState.Save(_paths, Saved));
        using SessionBrowser browser = new(_session, _host);
        Assert.Null(browser.Session.StateText);

        Answer? refusal = await browser.OpenAsync(_profile, _paths, Ct);
        Assert.True(StorageState.Save(_paths, "{\"cookies\":[\"later\"]}"));

        Assert.Null(refusal);
        Assert.Equal(Saved, browser.Session.StateText);
    }

    // The restart of a dead page opens from the file again, in a new browser of the same session.
    [Fact]
    public async Task Open_FromTheFileAgain_RecordsTheNewTextAsync()
    {
        Assert.True(StorageState.Save(_paths, Saved));
        using SessionBrowser old = new(_session, _host);
        Assert.Null(await old.OpenAsync(_profile, _paths, Ct));
        const string Later = "{\"cookies\":[\"later\"]}";
        Assert.True(StorageState.Save(_paths, Later));
        using SessionBrowser fresh = new(_session, _host);

        Answer? refusal = await fresh.OpenAsync(_profile, _paths, Ct);

        Assert.Null(refusal);
        Assert.Equal(Later, fresh.Session.StateText);
    }

    [Fact]
    public async Task Open_CarriedWithNoEarlierOpenFromTheFile_RecordsNoStateAsync()
    {
        Assert.True(StorageState.Save(_paths, Saved));
        using SessionBrowser browser = new(_session, _host);

        Answer? refusal = await browser.OpenAsync(_profile, _paths, FakeContext.Make().Context, TimeSpan.FromSeconds(5), Ct);

        Assert.Null(refusal);
        Assert.Null(browser.Session.StateText);
    }

    // The swap of a cache clear: the carried open is made by a new browser of the same session, which takes the place of
    // the one that opened from the file.
    [Fact]
    public async Task Open_CarriedAfterAnOpenFromTheFile_KeepsTheTextOfTheFileOpenAsync()
    {
        Assert.True(StorageState.Save(_paths, Saved));
        using SessionBrowser old = new(_session, _host);
        Assert.Null(await old.OpenAsync(_profile, _paths, Ct));
        _session.Browser = old;
        Assert.True(StorageState.Save(_paths, "{\"cookies\":[\"later\"]}"));
        using SessionBrowser fresh = new(_session, _host);

        Answer? refusal = await fresh.OpenAsync(_profile, _paths, old.Context, TimeSpan.FromSeconds(5), Ct);

        // The fake context gives "{}" as its state: neither it nor the later file replaces the record.
        Assert.Null(refusal);
        Assert.Equal(Saved, fresh.Session.StateText);
    }

    [Fact]
    public async Task Open_Refused_RecordsNoStateAsync()
    {
        using SessionBrowser browser = new(_session, _host);

        Answer? refusal = await browser.OpenAsync(_profile, _paths, Ct);

        Assert.Equal(new Answer("login expired: run uicheck login lab", ExitCode.Unavailable), refusal);
        Assert.Null(browser.Session.StateText);
    }

    [Fact]
    public async Task Open_RefusedAfterAnOpenFromTheFile_KeepsTheRecordAsync()
    {
        Assert.True(StorageState.Save(_paths, Saved));
        using SessionBrowser old = new(_session, _host);
        Assert.Null(await old.OpenAsync(_profile, _paths, Ct));
        File.Delete(_paths.StorageStatePath);
        using SessionBrowser fresh = new(_session, _host);

        Answer? refusal = await fresh.OpenAsync(_profile, _paths, Ct);

        Assert.Equal(new Answer("login expired: run uicheck login lab", ExitCode.Unavailable), refusal);
        Assert.Equal(Saved, fresh.Session.StateText);
    }
}
