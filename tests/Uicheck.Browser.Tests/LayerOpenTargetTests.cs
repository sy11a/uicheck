using Microsoft.Playwright;
using Uicheck.Core;
using Uicheck.Core.Browser;
using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Plan;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Browser.Tests;

// The open target of the layer, asked when the session has a page: the layer opens its URL with a tag and a note, or
// refuses the target with its own answer and the page goes nowhere, or does not own the text and the core resolves it.
// cache expect <target> resolves the target the same way. A layer that keeps the default open target opens the URL and
// the note of OpenUrl and OpenNote.
public sealed class LayerOpenTargetTests
{
    private const string Session = "h";

    // A target the layer opens on a page of the site that answers 200.
    private const string Dash = "DASH1";

    // A target the layer opens on a path the fixture does not know: it answers 404.
    private const string Missing = "DASH404";

    // A target the layer opens with a tag of two lines.
    private const string Broken = "DASHNL";

    // A target the layer opens on a page that answers 200 with a tag that reads as a status of the core.
    private const string Forged = "DASHST";

    // A target the layer opens on a page that answers 200 with a note that reads as a status of the core.
    private const string NoteStatus = "DASHNS";

    // A target the layer opens on a page that answers 200 with a note that reads as a build of the core.
    private const string NoteBuild = "DASHNB";

    // A target whose text ends with ';', opened on a path the fixture does not know: it answers 404.
    private const string MissingSemicolon = "DASH404;";

    // A target the layer refuses.
    private const string Refused = "DASHNO";

    private const string Note = "dash note";

    private const string Tag = "kind=dash";

    private const string DashPath = "/__controls";

    private const string MissingPath = "/__layer-open-missing";

    private static readonly Answer _refusal = new("dashboard refused: not a dashboard of the site", ExitCode.Usage);

    // The fake layer on the site of the profile: the dashboards above, null for any other text.
    private static OpenTargetLayer Layer()
    {
        return new OpenTargetLayer((profile, text) => text switch
        {
            Dash => LayerOpen.To(new Uri(profile.BaseUrl, DashPath), Note, Tag),
            Missing => LayerOpen.To(new Uri(profile.BaseUrl, MissingPath), Note, Tag),
            Broken => LayerOpen.To(new Uri(profile.BaseUrl, DashPath), Note, "kind=dash\nsecond line"),
            Forged => LayerOpen.To(new Uri(profile.BaseUrl, DashPath), Note, "status=500"),
            NoteStatus => LayerOpen.To(new Uri(profile.BaseUrl, DashPath), "status=503", Tag),
            NoteBuild => LayerOpen.To(new Uri(profile.BaseUrl, DashPath), "build=p\"9.9\"", Tag),
            MissingSemicolon => LayerOpen.To(new Uri(profile.BaseUrl, MissingPath), Note, Tag),
            Refused => LayerOpen.Refuse(_refusal),
            _ => null,
        });
    }

    // The paths the page went to since the log was cleared: the login probe of the host left out.
    private static string[] PagePaths(LabHost lab) =>
        [.. lab.Fixture.RequestedPaths.Where(path => !path.StartsWith("/__login/", StringComparison.Ordinal))];

    // The URL of the main frame the session last noted.
    private static async Task<string> LastUrlAsync(LabHost lab)
    {
        lab.Probe = (session, _) => Task.FromResult(new Answer(session.LastUrl?.AbsoluteUri ?? "none", ExitCode.Ok));
        HostReply reply = await lab.AskAsync(Session, "__probe");
        Assert.Equal(0, reply.Code);
        return reply.Line;
    }

    [Fact]
    public async Task Open_ATargetOfTheLayer_GoesToTheUrlOfTheLayerAsync()
    {
        OpenTargetLayer layer = Layer();
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: layer));

        HostReply open = await lab.AskAsync(Session, "open", Dash);

        Assert.True(open.Code is 0, open.Line);
        Assert.StartsWith("opened " + Dash, open.Line, StringComparison.Ordinal);
        Assert.Equal(1, layer.OpenTargetCalls);
        Assert.Contains(DashPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
        Assert.Equal(lab.Url(DashPath).AbsoluteUri, await LastUrlAsync(lab));
    }

    [Fact]
    public async Task Open_ATargetOfTheLayer_TellsTheTagThenTheNoteAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));

        HostReply open = await lab.AskAsync(Session, "open", Dash);

        Assert.Equal(new HostReply("opened " + Dash + " " + Tag + "; " + Note, 0), open);
    }

    // The status stays right after the address, the tag after it and the note after the line: the reasons of a check
    // still read the status.
    [Fact]
    public async Task Open_ATargetOfTheLayerThatAnswers404_TellsTheStatusFirstAndTheReasonReadsItAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));

        HostReply open = await lab.AskAsync(Session, "open", Missing);

        Assert.Equal(new HostReply("opened " + Missing + " status=404 " + Tag + "; " + Note, 0), open);
        Assert.Contains(MissingPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
        Assert.Equal(404, Reason.OpenStatus(open.Line));
        Assert.False(Reason.IsServerError(open.Line));
    }

    [Fact]
    public async Task Open_ARefusedTarget_AnswersTheRefusalAndGoesNowhereAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));
        HostReply first = await lab.AskAsync(Session, "open", "/");
        Assert.True(first.Code is 0, first.Line);
        string before = await LastUrlAsync(lab);
        lab.Fixture.ClearRequestLog();

        HostReply open = await lab.AskAsync(Session, "open", Refused);

        Assert.Equal(new HostReply(_refusal.Line, (int)_refusal.Code), open);
        Assert.Empty(PagePaths(lab));
        Assert.Equal(before, await LastUrlAsync(lab));
        Assert.Equal(lab.Url("/").AbsoluteUri, before);
    }

    [Fact]
    public async Task Open_ATagOfTwoLines_IsDroppedAndTheOpenSucceedsAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));

        HostReply open = await lab.AskAsync(Session, "open", Broken);

        Assert.Equal(new HostReply("opened " + Broken + "; " + Note, 0), open);
        Assert.DoesNotContain("kind=dash", open.Line, StringComparison.Ordinal);
        Assert.Contains(DashPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    // A tag of the layer never passes for the status of the core: a tag that reads as one is dropped, the page answers
    // 200 and the reasons of a check read no status and no server error.
    [Fact]
    public async Task Open_ATagThatReadsAsAStatus_IsDroppedAndTheReasonReadsNoStatusAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));

        HostReply open = await lab.AskAsync(Session, "open", Forged);

        Assert.Equal(new HostReply("opened " + Forged + "; " + Note, 0), open);
        Assert.DoesNotContain("status=", open.Line, StringComparison.Ordinal);
        Assert.Null(Reason.OpenStatus(open.Line));
        Assert.False(Reason.IsServerError(open.Line));
        Assert.Contains(DashPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    // A note of the layer never passes for the status of the core: a note that reads as one is dropped, the page
    // answers 200 and the reasons of a check read no status and no server error.
    [Fact]
    public async Task Open_ANoteThatReadsAsAStatus_IsDroppedAndTheReasonReadsNoStatusAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));

        HostReply open = await lab.AskAsync(Session, "open", NoteStatus);

        Assert.Equal(new HostReply("opened " + NoteStatus + " " + Tag, 0), open);
        Assert.DoesNotContain("status=", open.Line, StringComparison.Ordinal);
        Assert.Null(Reason.OpenStatus(open.Line));
        Assert.False(Reason.IsServerError(open.Line));
        Assert.Contains(DashPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    // A note of the layer never passes for the build of the core: a note that reads as one is dropped and the reader
    // of the answer finds no build.
    [Fact]
    public async Task Open_ANoteThatReadsAsABuild_IsDroppedAndNoBuildIsReadAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));

        HostReply open = await lab.AskAsync(Session, "open", NoteBuild);

        Assert.Equal(new HostReply("opened " + NoteBuild + " " + Tag, 0), open);
        Assert.DoesNotContain("build=", open.Line, StringComparison.Ordinal);
        Assert.Null(AnswerReading.Build(open.Line));
        Assert.Contains(DashPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }

    // The shown address never ends with ';': a trailing ';' is written %3B, so the status of a page that answers 404
    // stays right after the address and the reasons of a check read it.
    [Fact]
    public async Task Open_ATargetOfTheLayerEndingWithASemicolon_ShowsItEscapedAndTheReasonReadsTheStatusAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));

        HostReply open = await lab.AskAsync(Session, "open", MissingSemicolon);

        Assert.Equal(new HostReply("opened DASH404%3B status=404 " + Tag + "; " + Note, 0), open);
        Assert.Equal(404, Reason.OpenStatus(open.Line));
        Assert.False(Reason.IsServerError(open.Line));
    }

    // A path of the site whose address ends with ';' is shown with each trailing ';' as %3B and a ';' in the middle
    // unchanged; the fixture does not know the path, and the status 404 is read right after the address.
    [Fact]
    public async Task Open_APathEndingWithSemicolons_ShowsThemEscapedAndTheReasonReadsTheStatusAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));
        const string Path = "/__layer-open-a;b;;";
        string address = lab.Url(Path).AbsoluteUri;
        Assert.EndsWith(";;", address, StringComparison.Ordinal);

        HostReply open = await lab.AskAsync(Session, "open", Path);

        Assert.Equal(new HostReply("opened " + address[..^2] + "%3B%3B status=404", 0), open);
        Assert.Contains("a;b%3B%3B", open.Line, StringComparison.Ordinal);
        Assert.Equal(404, Reason.OpenStatus(open.Line));
        Assert.False(Reason.IsServerError(open.Line));
    }

    // The layer does not own the text: the core resolves it as a path of the site, as before.
    [Fact]
    public async Task Open_ATextTheLayerDoesNotOwn_IsResolvedByTheCoreAsync()
    {
        OpenTargetLayer layer = Layer();
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: layer));

        HostReply open = await lab.AskAsync(Session, "open", DashPath);

        Assert.Equal(new HostReply("opened " + lab.Url(DashPath).AbsoluteUri, 0), open);
        Assert.Contains(DashPath, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
        Assert.True(layer.OpenTargetCalls > 0);
    }

    // cache expect resolves the target through the open target of the layer: on the page of the target it is the
    // verdict, on another page the page left the target.
    [Fact]
    public async Task CacheExpect_ATargetOfTheLayer_IsResolvedThroughItsOpenTargetAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));
        HostReply open = await lab.AskAsync(Session, "open", Dash);
        Assert.True(open.Code is 0, open.Line);

        HostReply onTarget = await lab.AskAsync(Session, "cache", "expect", Dash);
        HostReply elsewhere = await lab.AskAsync(Session, "cache", "expect", Missing);

        Assert.Equal(new HostReply(OpenTargetLayer.CacheLine, 0), onTarget);
        Assert.Equal(new HostReply(CacheCommand.PageLeft, 3), elsewhere);
    }

    [Fact]
    public async Task CacheExpect_ARefusedTarget_AnswersTheRefusalAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: Layer()));
        HostReply open = await lab.AskAsync(Session, "open", Dash);
        Assert.True(open.Code is 0, open.Line);

        HostReply reply = await lab.AskAsync(Session, "cache", "expect", Refused);

        Assert.Equal(new HostReply(_refusal.Line, (int)_refusal.Code), reply);
    }

    // The default open target of a layer is the URL of OpenUrl with the note of OpenNote and no tag; a text the layer
    // does not own has none.
    [Fact]
    public async Task OpenTarget_TheDefault_IsTheUrlAndTheNoteOfTheLayerAsync()
    {
        OpenUrlLayer layer = new();
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: layer));
        HostReply first = await lab.AskAsync(Session, "open", "/");
        Assert.True(first.Code is 0, first.Line);
        LayerOpen? named = null;
        LayerOpen? other = null;
        Uri? url = null;
        string? note = null;
        lab.Probe = async (session, cancellationToken) =>
        {
            IPage page = session.Page ?? throw new InvalidOperationException("no page");
            SiteProfile profile = session.Context.Options.Profile ?? throw new InvalidOperationException("no profile");
            ISiteLayer asked = layer;
            named = await asked.OpenTargetAsync(page, profile, OpenUrlLayer.Screen, cancellationToken);
            other = await asked.OpenTargetAsync(page, profile, "/", cancellationToken);
            url = asked.OpenUrl(profile, OpenUrlLayer.Screen);
            note = asked.OpenNote(profile, OpenUrlLayer.Screen);
            return new Answer("asked", ExitCode.Ok);
        };

        HostReply probe = await lab.AskAsync(Session, "__probe");

        Assert.Equal(new HostReply("asked", 0), probe);
        Assert.NotNull(named);
        Assert.Equal(url, named.Url);
        Assert.Equal(lab.Url(OpenUrlLayer.Path), named.Url);
        Assert.Equal(note, named.Note);
        Assert.Equal(OpenUrlLayer.Note, named.Note);
        Assert.Null(named.Tag);
        Assert.Null(named.Refusal);
        Assert.Null(other);
    }

    // A layer that keeps the default open target answers an open as it did before: the name, then the note.
    [Fact]
    public async Task Open_WithTheDefaultOpenTarget_KeepsTheAnswerOfOpenUrlAndOpenNoteAsync()
    {
        await using LabHost lab = await LabHost.StartAsync(login: true, acuui: true, new LabSite(Layer: new OpenUrlLayer()));

        HostReply open = await lab.AskAsync(Session, "open", OpenUrlLayer.Screen);

        Assert.Equal(new HostReply("opened " + OpenUrlLayer.Screen + "; " + OpenUrlLayer.Note, 0), open);
        Assert.Contains(OpenUrlLayer.Path, lab.Fixture.RequestedPaths, StringComparer.Ordinal);
    }
}
