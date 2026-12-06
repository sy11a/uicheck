using System.Runtime.CompilerServices;
using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The selector engine the check of a frame asks with: whether the document of a frame is on the
/// origin of the document of the main frame of its page, asked in the frame's isolated world,
/// where no script of any page runs. Every driver of Playwright the tool reads frames with has it
/// registered before its first context: the host's, and the one of a parked test. A driver
/// without it fails the check, and a frame it checks is never read.
/// </summary>
public static class FrameReach
{
    /// <summary>
    /// The name of the engine.
    /// </summary>
    internal const string Engine = "uicheck-reach";

    /// <summary>
    /// The selector that matches the root of the document of a frame on the origin of the main
    /// frame of its page, and nothing in any other.
    /// </summary>
    internal const string Reached = Engine + "=" + Yes;

    /// <summary>
    /// The selector that matches the root of the document of a frame on another origin than the
    /// main frame of its page, or on an opaque one, and nothing in any other.
    /// </summary>
    internal const string NotReached = Engine + "=" + No;

    /// <summary>
    /// The selector that matches the root of the document of a frame on the origin of the main
    /// frame of its page, as <see cref="Reached"/> does, and marks that document with the mark of
    /// a seal (<see cref="FrameSeal"/>) in the same query.
    /// </summary>
    /// <param name="mark">The mark of the seal.</param>
    /// <returns>The selector.</returns>
    internal static string Marking(string mark) => Engine + "=" + MarkWord + mark;

    /// <summary>
    /// The selector that matches the root of the document of a frame on the origin of the main
    /// frame of its page, as <see cref="Reached"/> does, only when that document holds the mark of
    /// a seal (<see cref="FrameSeal"/>): a document loaded after the mark never holds it.
    /// </summary>
    /// <param name="mark">The mark of the seal.</param>
    /// <returns>The selector.</returns>
    internal static string Holding(string mark) => Engine + "=" + HeldWord + mark;

    // The words of the selectors: the two verdicts, and the heads of the words of a seal, followed
    // by its mark.
    private const string Yes = "yes";
    private const string No = "no";
    private const string MarkWord = "mark-";
    private const string HeldWord = "held-";

    // The engine. Playwright runs an engine registered as a content script in the isolated
    // world of the frame (created with universal access), never in the world of the page: no
    // script of the page, or of a page that holds it, redefines what it reads there. It is asked
    // for a frame that is not the main frame of its page only. It reads the origin of the frame's
    // own window and of the top window (self.origin and top.origin), which the browser gives from
    // the security origin of each document: an opaque origin (a sandbox without
    // allow-same-origin, inherited or sent by the server) is "null", an empty document takes the
    // origin of the document that made it, and a window in another process gives nothing. The
    // verdict is yes only for an origin that is not opaque and equals the origin of the top
    // window, in a window that is nested in its top window: it is not its own top and not its own
    // parent, it has a frame element, and neither it nor its top window is in a fenced frame.
    // The fence attribute is read through its own accessor, on the window or on the prototype of
    // windows, never by name: a browser without it would give an element or a frame named fence
    // of the document there instead. No accessor means a browser without fenced frames (not
    // fenced); a fence property that is no accessor, or a getter that throws, makes the verdict
    // no. In this world no script of a page defines a property, so the accessor found is the
    // browser's own. A fenced frame is its own top and its own parent and has no
    // frame element, so the origin of its top is its own and says nothing of the page: it is
    // never yes. Any failure is no. The engine matches the root of the document when the word of
    // the selector is the verdict, so a query that the driver could not run in the document (the
    // document is being replaced: it matches nothing either way) is never taken for an answer.
    // The word of a seal (mark- or held- and the mark) matches only on yes: mark- adds the mark
    // to the marks of the document, held- matches only a document that holds it. The marks live
    // in this world of this document alone: the engine is made anew for each document's world,
    // and no script of any page sees or sets them. A driver without the engine refuses the
    // selector itself (an unknown engine), and the check fails at once (FrameCheckException).
    private const string Script = """
        {
          marks: new WeakMap(),
          fenced(w) {
            const own = Object.getOwnPropertyDescriptor(w, 'fence');
            const found = own !== undefined ? own : Object.getOwnPropertyDescriptor(Window.prototype, 'fence');
            if (found === undefined) {
              return false;
            }
            if (typeof found.get !== 'function') {
              throw new TypeError('fence is not the attribute of the browser');
            }
            return found.get.call(w) != null;
          },
          query(root, word) {
            return this.queryAll(root, word)[0] || null;
          },
          queryAll(root, word) {
            let verdict = 'no';
            try {
              const own = self.origin;
              const page = top.origin;
              if (typeof own === 'string' && own !== 'null' && own === page
                && self !== top && parent !== self && self.frameElement !== null
                && !this.fenced(self) && !this.fenced(top)) {
                verdict = 'yes';
              }
            } catch {
              verdict = 'no';
            }
            const held = root.ownerDocument || root;
            let matched = verdict === word;
            if (verdict === 'yes' && word.length > 5 && word.startsWith('mark-')) {
              let marks = this.marks.get(held);
              if (!marks) {
                marks = new Set();
                this.marks.set(held, marks);
              }
              marks.add(word.slice(5));
              matched = true;
            } else if (verdict === 'yes' && word.length > 5 && word.startsWith('held-')) {
              const marks = this.marks.get(held);
              matched = marks !== undefined && marks.has(word.slice(5));
            }
            if (!matched) {
              return [];
            }
            return [held.documentElement || root];
          }
        }
        """;

    // The registrations made so far, by the selectors of each driver: one per driver.
    private static readonly ConditionalWeakTable<ISelectors, Task> _registered = [];

    // The gate of the registrations.
    private static readonly Lock _gate = new();

    /// <summary>
    /// Registers the engine of the check with a driver of Playwright, once for the driver: a
    /// second call waits for the first. It must come before the driver makes its first context.
    /// A registration that failed is made again by the next call.
    /// </summary>
    /// <param name="playwright">The driver.</param>
    /// <returns>The task of the registration.</returns>
    [CLSCompliant(false)]
    public static Task RegisterAsync(IPlaywright playwright)
    {
        ArgumentNullException.ThrowIfNull(playwright);
        ISelectors selectors = playwright.Selectors;
        lock (_gate)
        {
            if (_registered.TryGetValue(selectors, out Task? made) && !made.IsFaulted && !made.IsCanceled)
            {
                return made;
            }

            Task registration = selectors.RegisterAsync(Engine, new SelectorsRegisterOptions { Script = Script, ContentScript = true });
            _registered.AddOrUpdate(selectors, registration);
            return registration;
        }
    }
}
