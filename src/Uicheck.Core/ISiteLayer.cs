using Microsoft.Playwright;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;

[assembly: CLSCompliant(true)]

namespace Uicheck.Core;

/// <summary>
/// A site layer adds commands, an address resolver and cache hints to the core.
/// The layers are compiled into the <c>uicheck</c> executable; the site profile picks one.
/// The commands of a layer come with the host of the site: they are part of the layer
/// contract of the host, so that the contract of a layer stays free of the host.
/// </summary>
[CLSCompliant(false)]
public interface ISiteLayer
{
    // The name of the layer: the one a site profile uses to pick the layer.
    string Name { get; }

    /// <summary>
    /// Gives the layer the profile of its site: the host calls it when it starts, before the
    /// first command, and so does every other owner of a layer. One instance of a layer serves
    /// one origin: a profile on another origin is refused, and the first origin stays.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <returns>True when the layer serves the origin of the profile; false when it serves another one.</returns>
    bool ForSite(SiteProfile profile);

    /// <summary>
    /// Resolves an address of the layer: it is asked before the prefixes of the core, and
    /// a null answer means that the text is not an address of the layer. It must not fetch
    /// anything for a text it does not own.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="command">The name of the command that asks for the address.</param>
    /// <param name="text">The address as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The address of the layer, or null when the text is not one of it.</returns>
    [CLSCompliant(false)]
    Task<AddressResolution?> ResolveAsync(
        IPage page,
        string command,
        string text,
        CancellationToken cancellationToken);

    /// <summary>
    /// Resolves an address of the layer in the document of a frame: the frame-aware read
    /// of <see cref="ResolveAsync(IPage, string, string, CancellationToken)"/>. The core hands
    /// the frame its command addresses: the main frame of the page at <c>top</c>, the current
    /// frame of the tab in it. A layer that does not follow the frames of its pages keeps the
    /// default: the read of the page alone.
    /// </summary>
    /// <param name="frame">The frame the command addresses: its document is the one the read reads.</param>
    /// <param name="command">The name of the command that asks for the address.</param>
    /// <param name="text">The address as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The address of the layer, or null when the text is not one of it.</returns>
    [CLSCompliant(false)]
    async Task<AddressResolution?> ResolveAsync(
        IFrame frame,
        string command,
        string text,
        CancellationToken cancellationToken)
    {
        AddressResolution? resolved = await ResolveAsync(frame.Page, command, text, cancellationToken).ConfigureAwait(false);
        return resolved;
    }

    /// <summary>
    /// The URL of a target of the layer: it is asked before the URL of the core, and a
    /// null answer means that the text is not an open target of the layer.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <returns>The URL to open, or null when the text is not a target of the layer.</returns>
    Uri? OpenUrl(SiteProfile profile, string text);

    /// <summary>
    /// A short note the open answer adds after its line when the layer opened another URL
    /// than the target names (a page of the site that serves the same content better). The
    /// core asks only for a target the layer owns. A layer that opens what is typed keeps the
    /// default: none.
    /// </summary>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <returns>The note, a fixed text of the layer without page content; null for none.</returns>
    string? OpenNote(SiteProfile profile, string text) => null;

    /// <summary>
    /// The open target of the layer, given the page whose context may fetch: it is asked
    /// before the URL of the core when the browser is there, and a null answer means that the
    /// text is not an open target of the layer. A layer that resolves its targets without the
    /// page keeps the default: the URL of <see cref="OpenUrl"/> with the note of
    /// <see cref="OpenNote"/>, and no tag.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The open of the layer, a refusal of the target, or null when the text is not a target of the layer.</returns>
    [CLSCompliant(false)]
    Task<LayerOpen?> OpenTargetAsync(IPage page, SiteProfile profile, string text, CancellationToken cancellationToken) =>
        Task.FromResult(OpenUrl(profile, text) is { } url ? LayerOpen.To(url, OpenNote(profile, text), tag: null) : null);

    /// <summary>
    /// The open target of the layer when the shell of the site is asked for: the open of
    /// <see cref="OpenTargetAsync(IPage, SiteProfile, string, CancellationToken)"/> with the
    /// page the site shows its screens in kept as it is, where the layer would have opened
    /// the screen page alone. A layer without a shell of its own keeps the default: the open
    /// without the shell asked for.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="profile">The profile of the site.</param>
    /// <param name="text">The target as the agent typed it.</param>
    /// <param name="shell">True when the shell of the site is asked for, by the open itself or
    /// by the profile of the site.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The open of the layer, a refusal of the target, or null when the text is not a target of the layer.</returns>
    [CLSCompliant(false)]
    async Task<LayerOpen?> OpenTargetAsync(
        IPage page,
        SiteProfile profile,
        string text,
        bool shell,
        CancellationToken cancellationToken)
    {
        LayerOpen? open = await OpenTargetAsync(page, profile, text, cancellationToken).ConfigureAwait(false);
        return open;
    }

    /// <summary>
    /// The build of the open page: the marker of the layer, asked when the profile of the
    /// site does not name one. A null answer means that the page has no build; a page that does
    /// not answer in time throws <see cref="TimeoutException"/>.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The marker of the build, or null when the page has none.</returns>
    [CLSCompliant(false)]
    Task<string?> BuildMarkerAsync(IPage page, CancellationToken cancellationToken);

    /// <summary>
    /// The build of the document of a frame: the frame-aware read of
    /// <see cref="BuildMarkerAsync(IPage, CancellationToken)"/>. The core hands the frame its
    /// command addresses: the main frame of the page at <c>top</c>, the current frame of the tab
    /// in it. A layer that does not follow the frames of its pages keeps the default: the build
    /// of the page.
    /// </summary>
    /// <param name="frame">The frame the command addresses: its document is the one the read reads.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The marker of the build, or null when the document has none.</returns>
    [CLSCompliant(false)]
    async Task<string?> BuildMarkerAsync(IFrame frame, CancellationToken cancellationToken)
    {
        string? build = await BuildMarkerAsync(frame.Page, cancellationToken).ConfigureAwait(false);
        return build;
    }

    /// <summary>
    /// The answer of the cache command of the layer: it is asked before the path of the
    /// core, and a null answer means that the core answers the command.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command, or null when the core answers it.</returns>
    [CLSCompliant(false)]
    Task<Answer?> CacheAsync(IPage page, CancellationToken cancellationToken);

    /// <summary>
    /// The answer of the cache command of the layer in the document of a frame: the
    /// frame-aware read of <see cref="CacheAsync(IPage, CancellationToken)"/>. The core hands
    /// the frame its command addresses: the main frame of the page at <c>top</c>, the current
    /// frame of the tab in it. A layer that does not follow the frames of its pages keeps the
    /// default: the verdict of the page.
    /// </summary>
    /// <param name="frame">The frame the command addresses: its document is the one the read reads.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the command, or null when the core answers it.</returns>
    [CLSCompliant(false)]
    async Task<Answer?> CacheAsync(IFrame frame, CancellationToken cancellationToken)
    {
        Answer? answer = await CacheAsync(frame.Page, cancellationToken).ConfigureAwait(false);
        return answer;
    }

    /// <summary>
    /// Waits until the open page is ready for a command: a page of the layer that builds
    /// itself after its load (a script application) holds the command until it is built,
    /// within a bound of the layer. The core asks after an open and before a command reads
    /// or acts on the page. A layer whose pages are ready at their load keeps the default:
    /// ready at once.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the page is ready, or is not one the layer waits for; the one-line
    /// answer of the caller when the page did not get ready within the bound.</returns>
    [CLSCompliant(false)]
    Task<Answer?> ReadyAsync(IPage page, CancellationToken cancellationToken) => Task.FromResult<Answer?>(null);

    /// <summary>
    /// Waits until the document of a frame is ready for a command: the frame-aware wait of
    /// <see cref="ReadyAsync(IPage, CancellationToken)"/>. The core hands the frame its command
    /// addresses: the main frame of the page at <c>top</c>, the current frame of the tab in it.
    /// A layer whose pages are ready at their load keeps the default: ready at once.
    /// </summary>
    /// <param name="frame">The frame the command addresses: its document is the one the wait watches.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>Null when the document is ready, or is not one the layer waits for; the one-line
    /// answer of the caller when it did not get ready within the bound.</returns>
    [CLSCompliant(false)]
    async Task<Answer?> ReadyAsync(IFrame frame, CancellationToken cancellationToken)
    {
        Answer? notReady = await ReadyAsync(frame.Page, cancellationToken).ConfigureAwait(false);
        return notReady;
    }

    /// <summary>
    /// The elements of the page that hold the text of a find but are not shown: the core
    /// asks when nothing the page shows matches. A layer that knows where its pages hide
    /// content (closed tabs) names each element and the tab that holds it; it never opens
    /// the tab. A layer that does not know keeps the default: none. A layer whose read of
    /// the page refuses (a table of its markers that does not load, say) fails the find
    /// with its refusal where it has no answer to return: it carries the refusal through
    /// the layer-refused exception of the browser, and the core answers the find with the
    /// one line of it.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="text">The text of the find, as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The hidden elements, in the order of the page; empty when there are none.</returns>
    [CLSCompliant(false)]
    Task<IReadOnlyList<HiddenMatch>> HiddenAsync(IPage page, string text, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<HiddenMatch>>([]);

    /// <summary>
    /// The elements of the document of a frame that hold the text of a find but are not
    /// shown: the frame-aware read of <see cref="HiddenAsync(IPage, string, CancellationToken)"/>.
    /// The core hands the frame its command addresses: the main frame of the page at
    /// <c>top</c>, the current frame of the tab in it. A layer that does not know keeps the
    /// default: none.
    /// </summary>
    /// <param name="frame">The frame the command addresses: its document is the one the read reads.</param>
    /// <param name="text">The text of the find, as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The hidden elements, in the order of the document; empty when there are none.</returns>
    [CLSCompliant(false)]
    async Task<IReadOnlyList<HiddenMatch>> HiddenAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        IReadOnlyList<HiddenMatch> hidden = await HiddenAsync(frame.Page, text, cancellationToken).ConfigureAwait(false);
        return hidden;
    }

    /// <summary>
    /// The elements the page shows whose label holds the text of a find, but whose
    /// accessible name does not: the page does not tie the label to them, so the snapshot of
    /// the page does not find them. A find and a bare-text address count them
    /// with the matches of the snapshot, each one by the address of the layer that names it.
    /// A layer that does not know labels of its own keeps the default: none.
    /// </summary>
    /// <param name="page">The page of the session.</param>
    /// <param name="text">The text of the find, as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The labeled elements, in the order the layer knows them; empty when there are none.</returns>
    [CLSCompliant(false)]
    Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IPage page, string text, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LabeledMatch>>([]);

    /// <summary>
    /// The elements the document of a frame shows whose label holds the text of a find, but
    /// whose accessible name does not: the frame-aware read of
    /// <see cref="LabeledAsync(IPage, string, CancellationToken)"/>. The core hands the frame
    /// its command addresses: the main frame of the page at <c>top</c>, the current frame of
    /// the tab in it. A layer that does not know keeps the default: none.
    /// </summary>
    /// <param name="frame">The frame the command addresses: its document is the one the read reads.</param>
    /// <param name="text">The text of the find, as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The labeled elements, in the order the layer knows them; empty when there are none.</returns>
    [CLSCompliant(false)]
    async Task<IReadOnlyList<LabeledMatch>> LabeledAsync(IFrame frame, string text, CancellationToken cancellationToken)
    {
        IReadOnlyList<LabeledMatch> labeled = await LabeledAsync(frame.Page, text, cancellationToken).ConfigureAwait(false);
        return labeled;
    }

    /// <summary>
    /// The refusal of the state of the wrapper of a control of the layer: the set and the
    /// act ask it after the state of the element itself is read, for an element that takes
    /// input by the words of the driver but whose control the layer knows to be disabled or
    /// read-only by the state of the wrapper it sits in (the attribute may sit on the
    /// wrapper of the control or on a container of it, not on the element the address
    /// resolved to). Null when the layer refuses nothing. A layer without wrappers of its
    /// own keeps the default: none refused.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <param name="writes">True for a write (the set): a read-only wrapper is refused as well.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the refusal; null when the wrapper takes input.</returns>
    [CLSCompliant(false)]
    Task<Answer?> StateRefusalAsync(Address address, bool writes, CancellationToken cancellationToken) =>
        Task.FromResult<Answer?>(null);

    /// <summary>
    /// The refusal of a value the field of the layer does not take: the set asks it before
    /// it writes, after the state of the element is checked. A field the layer knows as a
    /// dropdown refuses a value the dropdown does not hold, with the values it does hold.
    /// Null when the layer has nothing against the value. A layer that reads no values of
    /// its fields keeps the default: none refused.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <param name="value">The value as the agent typed it.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the refusal; null when the value may be written.</returns>
    [CLSCompliant(false)]
    Task<Answer?> ValueRefusalAsync(Address address, string value, CancellationToken cancellationToken) =>
        Task.FromResult<Answer?>(null);

    /// <summary>
    /// Tells why an address may not be the answer of an ask:
    /// the command <c>uicheck answer</c> asks after the address passed the plan schema's rule.
    /// A layer that knows the shapes of its addresses refuses the others; a layer that does
    /// not keeps the default: none refused.
    /// </summary>
    /// <param name="addr">The address of the answer.</param>
    /// <returns>Null when the address is taken; a short reason otherwise, without the address.</returns>
    string? AnswerRefusal(string addr) => null;

    /// <summary>
    /// Tells whether a text names one of the addresses of the layer: a pure check of the
    /// words alone, from the parsers of the addresses of the layer. The resolver asks it when
    /// the layer declined the text in a frame below the main frame of the page, to refuse the
    /// address instead of the find the bare text would degrade to. No page is touched,
    /// nothing is fetched, and nothing is thrown: a text that names no address of the layer
    /// answers false. A layer without addresses of its own keeps the default: none.
    /// </summary>
    /// <param name="text">The text as the agent typed it.</param>
    /// <returns>True when the text names an address of the layer.</returns>
    bool NamesAddress(string text) => false;

    /// <summary>
    /// The selector of the frame elements of a frame name of the layer (the frames its pages
    /// are built of): the frame command asks for a name that is neither <c>top</c> nor
    /// <c>#&lt;id&gt;</c>, and a null answer means that the name is not one of the layer. The
    /// core looks for the selector in every frame of the page and takes the frame of the last
    /// attached frame element it matches. A layer without frame names keeps the default: none.
    /// </summary>
    /// <param name="name">The name of the frame, as the agent typed it.</param>
    /// <returns>The selector of the frame elements; null when the name is not one of the layer.</returns>
    string? FrameSelector(string name) => null;
}
