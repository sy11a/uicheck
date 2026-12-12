using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Uicheck.Core.Host;
using Uicheck.Core.Output;

namespace Uicheck.Core.Browser;

/// <summary>
/// The press command: it presses a key or a chord (<c>press &lt;key&gt; [&lt;addr&gt;]</c>). With an
/// address, the element is resolved and waited for as the act command does, focused and
/// pressed; without one, the key goes to the element that has the focus, and the answer names
/// that element as page text. The key fits the grammar of <see cref="PressKey"/> before the
/// browser comes up.
/// </summary>
public sealed class PressCommand : ElementCommand
{
    // The most characters of the description of the focused element the answer shows.
    private const int MaxFocused = 60;

    // The most characters of each part of the description the page gives back.
    private const int MaxPart = 100;

    // The most characters the description can hold: two parts, a space and a '#'.
    private const int MaxDescription = (2 * MaxPart) + 2;

    // The word of the answer when the page does not tell which element has the focus: a fixed
    // word, never quoted, so it is never page text.
    private const string Unread = "element";

    // The most arguments of a press: a key and maybe an address. The maximum of the command and
    // the lookup of the client take it from this constant, so that the two cannot drift.
    internal const int MaxArgumentCount = 2;

    // The line of a press with more words than a key and an address: the refusal of the words
    // answers it, and the lookup of the client says it in front of a refused step of a do.
    internal const string UsageLine = "press takes a key and maybe an address";

    // The description of the element that has the focus: its role and its accessible name,
    // else its role and its id, else its id, else its tag. The page reads the explicit role,
    // else the role its tag implies; the name from aria-label, aria-labelledby, its labels,
    // the title, the placeholder, or the text of a button or a link. A focus inside a shadow
    // root is followed to its element.
    private const string DescribeScript = """
        max => {
          let element = document.activeElement;
          while (element && element.shadowRoot && element.shadowRoot.activeElement) {
            element = element.shadowRoot.activeElement;
          }
          if (!element) { return 'none'; }
          const cut = text => (text || '').replace(/\s+/g, ' ').trim().slice(0, max);
          const tag = element.tagName.toLowerCase();
          const type = (element.getAttribute('type') || '').toLowerCase();
          const implied = () => {
            if (tag === 'button') { return 'button'; }
            if (tag === 'a' && element.hasAttribute('href')) { return 'link'; }
            if (tag === 'select') { return 'combobox'; }
            if (tag === 'textarea') { return 'textbox'; }
            if (tag === 'input') {
              if (['checkbox', 'radio'].includes(type)) { return type; }
              if (['button', 'submit', 'reset'].includes(type)) { return 'button'; }
              return 'textbox';
            }
            return '';
          };
          const role = cut(element.getAttribute('role')) || implied();
          const labelled = (element.getAttribute('aria-labelledby') || '').split(/\s+/)
            .map(id => id && document.getElementById(id)).filter(Boolean)
            .map(node => node.textContent).join(' ');
          const labels = element.labels ? Array.from(element.labels).map(node => node.textContent).join(' ') : '';
          const shown = ['button', 'link'].includes(role) ? element.textContent : '';
          const name = cut(element.getAttribute('aria-label')) || cut(labelled) || cut(labels)
            || cut(element.getAttribute('title')) || cut(element.getAttribute('placeholder')) || cut(shown);
          const id = cut(element.id);
          if (role && name) { return role + ' ' + name; }
          if (role && id) { return role + ' #' + id; }
          if (id) { return '#' + id; }
          return role || tag;
        }
        """;

    // Where the focus of the page is, seen from the document of a frame: 0 on an element of
    // that document, 1 not in that document, 2 in a frame inside it (its active element is an
    // element that holds a document of its own: a frame, an object, an embed or a fenced frame).
    // A focus inside a shadow root is followed to its element. A script of the page that makes
    // the read fail gives 1: nothing is pressed.
    private const string FocusScript = """
        () => {
          try {
            if (!document.hasFocus()) { return 1; }
            let element = document.activeElement;
            while (element && element.shadowRoot && element.shadowRoot.activeElement) {
              element = element.shadowRoot.activeElement;
            }
            const tag = element && element.tagName ? element.tagName.toLowerCase() : '';
            return ['iframe', 'frame', 'object', 'embed', 'fencedframe'].includes(tag) ? 2 : 0;
          } catch (e) {
            return 1;
          }
        }
        """;

    // Focuses the element of an address as the driver focuses the element of a press (an
    // element with an editable content first takes the focus from the element that has it, and
    // an input that did not have the focus gets its caret at the start), then tells whether the
    // element holds the focus of the page: its document has the focus, and the focus is on the
    // element or on an element inside it, followed into shadow roots. An element that cannot
    // take the focus leaves it where it was, and a key pressed then would go there. An element
    // with no focus method, or a script of the page that makes the focus or the check fail,
    // gives false: no key is sent.
    private const string FocusOnScript = """
        element => {
          try {
            if (typeof element.focus !== 'function') { return false; }
            const owner = element.ownerDocument;
            const active = element.getRootNode().activeElement;
            const was = active === element && owner.hasFocus();
            if (element.isContentEditable && !was && active && active.blur) { active.blur(); }
            element.focus();
            element.focus();
            if (!was && element.nodeName.toLowerCase() === 'input') {
              try { element.setSelectionRange(0, 0); } catch (e) { }
            }
            if (!owner.hasFocus()) { return false; }
            let focused = owner.activeElement;
            while (focused) {
              if (focused === element || element.contains(focused)) { return true; }
              focused = focused.shadowRoot ? focused.shadowRoot.activeElement : null;
            }
            return false;
          } catch (e) {
            return false;
          }
        }
        """;

    // The head of the answer of a press without an address whose key would not go to the
    // current frame: the reason table classes it as a grounding miss.
    private const string NoFocusHead = "no focus in frame: ";

    // The head of the answer of a press with an address whose element does not hold the focus
    // once it is focused: the reason table classes it as an element that is there but not
    // usable, as one that is not shown.
    private const string NoFocusOnHead = "no focus: ";

    // Whether the key of the running press was sent, for the flow of that press alone: the
    // commands of several sessions run at once. Null for a press with no guard (a parked test).
    private static readonly AsyncLocal<StrongBox<bool>?> _sent = new();

    // The time a press may take.
    private static readonly TimeSpan _press = TimeSpan.FromSeconds(10);

    // The time past its own bound a press of a locator may take to say it ran out.
    private static readonly TimeSpan _late = TimeSpan.FromSeconds(1);

    // The time the page may take to name the element that has the focus.
    private static readonly TimeSpan _describe = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Starts the press command.
    /// </summary>
    /// <param name="host">The browser of the host.</param>
    [CLSCompliant(false)]
    public PressCommand(IHostBrowser host)
        : base(host)
    {
    }

    /// <inheritdoc/>
    public override string Name => "press";

    /// <inheritdoc/>
    protected override int MaxArguments => MaxArgumentCount;

    /// <inheritdoc/>
    protected override bool ReadsTab => false;

    /// <inheritdoc/>
    protected override bool OpensPages => true;

    /// <inheritdoc/>
    protected override Answer? Refuse(ReadOnlySpan<string> args) => Usage(args.ToArray());

    /// <summary>
    /// The refusal of the words of a press before the browser comes up: a key, maybe an
    /// address, and a key that fits the grammar.
    /// </summary>
    /// <param name="args">The arguments of the command: the key, then maybe the address.</param>
    /// <returns>Null when the words may run; the answer of the caller otherwise.</returns>
    public static Answer? Usage(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return args.Count switch
        {
            0 => new Answer("press needs a key", ExitCode.Usage),
            > MaxArgumentCount => new Answer(UsageLine, ExitCode.Usage),
            _ => PressKey.Refusal(args[0]),
        };
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunInPageAsync(
        HostSession session,
        string[] args,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(args);

        if (Usage(args) is { } usage)
        {
            return usage;
        }

        if (args.Length is 2)
        {
            // The address path of every element command reads the address first: the words
            // go to it address first, and the journal keeps them as the agent typed them.
            string[] addressFirst = [args[1], args[0]];
            return await base.RunInPageAsync(session, addressFirst, cancellationToken).ConfigureAwait(false);
        }

        if (AddressedFrame(session) is not { } frame)
        {
            return new Answer("browser closed: run the command again", ExitCode.Unavailable);
        }

        string key = args[0];
        return await GuardAsync(
            session,
            async () => await PressFocusedAsync(frame, session.Context.Options.SiteLayer, key, cancellationToken)
                .ConfigureAwait(false))
            .ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task<Answer> RunElementAsync(
        Address address,
        string[] args,
        HostSession session,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(args);

        // The words come address first here: the key is the second one.
        string key = args[1];
        Answer answer = await GuardAsync(
            session,
            async () => await PressOnAsync(address, key, cancellationToken).ConfigureAwait(false))
            .ConfigureAwait(false);
        return answer;
    }

    // The browser holds a key down from its key-down until its key-up, and the modifiers of a
    // chord around it, and keeps every key it holds for the later keys, clicks and pointer
    // actions of the page: a key it still holds comes again as a repeat, which a page may
    // ignore. A press that does not come back with an answer (a failure, a timeout, a stop)
    // once its key was sent may have left a key down, and the abandoned press may still run in
    // the browser after the answer, so no release sent now can be known to come after it. Such
    // a press marks the page of the session dead, a plain key as well as a chord: the next
    // command of the session gets a new context and page (the old context is closed, with every
    // key it held), and its answer says that the page restarted. A press that ends before its
    // key was sent leaves the page as it is.
    private static async Task<Answer> GuardAsync(HostSession session, Func<Task<Answer>> press)
    {
        StrongBox<bool> sent = new();
        _sent.Value = sent;
        bool answered = false;
        try
        {
            Answer answer = await press().ConfigureAwait(false);
            answered = true;
            return answer;
        }
        finally
        {
            if (!answered && sent.Value)
            {
                session.Browser?.MarkDead();
            }
        }
    }

    /// <summary>
    /// Focuses the element of a resolved address and presses the key on it, and names the
    /// address as the agent typed it: the work of the press command with an address, in a
    /// session or on the page of a parked test. An address in a frame other than the main one
    /// is bound to that frame already, so the key goes to the element in that frame. The key
    /// fits the grammar already. An element that does not hold the focus once it is focused
    /// gets no key (exit 1): the key would go to the element that has the focus, maybe in
    /// another document.
    /// </summary>
    /// <param name="address">The resolved address of the element.</param>
    /// <param name="key">The key or the chord.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the press.</returns>
    public static async Task<Answer> PressOnAsync(Address address, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        ArgumentNullException.ThrowIfNull(key);

        // The focus and the key share the time of one press. Each call of the locator ends in
        // its own time; a renderer that hangs keeps the driver from telling it, so each wait
        // gives the driver a moment past that time.
        long start = TimeProvider.System.GetTimestamp();
        bool holds = await PageCall.BoundAsync(
            address.Locator.EvaluateAsync<bool>(
                FocusOnScript,
                null,
                new LocatorEvaluateOptions { Timeout = (float)_press.TotalMilliseconds }),
            _press + _late,
            cancellationToken)
            .ConfigureAwait(false);
        if (!holds)
        {
            // No key is sent: the answer names the address as the agent typed it.
            return new Answer(NoFocusOnHead + address.Logical, ExitCode.CheckFalse);
        }

        // A time of zero is no limit to the driver: a press with no time left is not sent.
        TimeSpan left = _press - TimeProvider.System.GetElapsedTime(start);
        if (left < TimeSpan.FromMilliseconds(1))
        {
            throw new TimeoutException("The press ran out of time before its key.");
        }

        // The element holds the focus: the press of the locator focuses it again (a no-op on the
        // element that has it) and presses the key, and waits for what the key starts as before.
        _sent.Value?.Value = true;
        await PageCall.BoundAsync(
            address.Locator.PressAsync(key, new LocatorPressOptions { Timeout = (float)left.TotalMilliseconds }),
            left + _late,
            cancellationToken)
            .ConfigureAwait(false);

        // The answer names the address as the agent typed it, as the act command does: the
        // concrete locator holds the name of the element of the page, and it is text of the page.
        return new Answer("pressed " + key + " on " + address.Logical, ExitCode.Ok);
    }

    /// <summary>
    /// Presses the key on the element that has the focus, and names that element as page
    /// text: the work of the press command without an address, in a session or on the page of
    /// a parked test. A page of the layer that still builds itself is waited for first, as an
    /// address would wait for it. In a frame other than the main one, the key is pressed only
    /// when the focus of the page is on an element of that frame's document (exit 1 otherwise,
    /// and nothing is pressed); the element named is that focused one. The key fits the grammar
    /// already.
    /// </summary>
    /// <param name="frame">The frame the command addresses: the main frame of the page, or the current frame.</param>
    /// <param name="layer">The layer of the site; null when the site has none.</param>
    /// <param name="key">The key or the chord.</param>
    /// <param name="cancellationToken">The token that stops the command.</param>
    /// <returns>The answer of the press.</returns>
    [CLSCompliant(false)]
    public static async Task<Answer> PressFocusedAsync(
        IFrame frame,
        ISiteLayer? layer,
        string key,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(key);

        // A frame that went has no focus to press on: the answer names the command. The checks
        // around the reads of the focus are sealed: what they read is taken only from the
        // document the checks checked.
        FrameSeal seal = new();
        if (await FrameScope.RefusalAsync(frame, "press", seal, cancellationToken).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        IPage page = frame.Page;
        if (layer is not null
            && await layer.ReadyAsync(frame, cancellationToken).ConfigureAwait(false) is { } notReady)
        {
            // The frame may have gone, or moved to another origin, while the layer waited:
            // the not-ready answer is given only from the document the checks checked.
            return await FrameScope.RefusalAsync(frame, "press", seal, cancellationToken).ConfigureAwait(false) is { } gone
                ? gone
                : notReady;
        }

        // The key goes where the focus of the page is: in a frame, it is pressed only when the
        // focus is on an element of that frame's own document, never on one document described
        // and another pressed.
        if (!FrameScope.IsTop(frame) && await FocusAwayAsync(frame, cancellationToken).ConfigureAwait(false) is { } away)
        {
            // The frame may have gone, or moved to another origin, while its focus was read.
            return await FrameScope.RefusalAsync(frame, "press", seal, cancellationToken).ConfigureAwait(false) ?? away;
        }

        // The element is named before the press: the press may move the focus (Tab) or leave
        // the page, and the answer names the element the key went to.
        string? focused = await PageCall
            .BoundAsync(frame.EvaluateAsync<string?>(DescribeScript, MaxPart), _describe, cancellationToken)
            .ConfigureAwait(false);

        // The frame may have gone, or moved to another origin, while the focus was read: the
        // element read is not named, and no key is pressed.
        if (await FrameScope.RefusalAsync(frame, "press", seal, cancellationToken).ConfigureAwait(false) is { } moved)
        {
            return moved;
        }

        // The script runs in the world of the page, which may change what it calls: a text
        // longer than the script can make is not read at all.
        string shown = focused is null || focused.Length > MaxDescription
            ? Unread
            : PageText.Quote(focused, MaxFocused);

        _sent.Value?.Value = true;
        await PageCall.BoundAsync(page.Keyboard.PressAsync(key), _press, cancellationToken).ConfigureAwait(false);

        // The description is text of the page: quoted, cut and marked as page content, after
        // the fixed word that tells it from an address.
        return new Answer("pressed " + key + " on focused " + shown, ExitCode.Ok);
    }

    // The answer of a press in a frame whose document does not hold the focus of the page, or
    // whose focus is in a frame inside it; null when the focus is on an element of the frame.
    private static async Task<Answer?> FocusAwayAsync(IFrame frame, CancellationToken cancellationToken)
    {
        int focus = await PageCall
            .BoundAsync(frame.EvaluateAsync<int>(FocusScript), _describe, cancellationToken)
            .ConfigureAwait(false);
        return focus switch
        {
            0 => null,
            2 => new Answer(
                NoFocusHead + "the focus is in a frame inside it, press with an address or switch to that frame",
                ExitCode.CheckFalse),
            _ => new Answer(
                NoFocusHead + "the focus is outside it, press with an address or focus an element of the frame first",
                ExitCode.CheckFalse),
        };
    }
}
