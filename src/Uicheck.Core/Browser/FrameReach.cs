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

    // The words of the two selectors.
    private const string Yes = "yes";
    private const string No = "no";

    // The engine. Playwright runs an engine registered as a content script in the isolated
    // world of the frame (created with universal access), never in the world of the page: no
    // script of the page, or of a page that holds it, redefines what it reads there. It reads
    // the origin of the frame's own window and of the top window (self.origin and top.origin),
    // which the browser gives from the security origin of each document: an opaque origin (a
    // sandbox without allow-same-origin, inherited or sent by the server) is "null", an empty
    // document takes the origin of the document that made it, and a window in another process
    // gives nothing. The verdict is yes only for an origin that is not opaque and equals the
    // origin of the top window; any failure is no. The engine matches the root of the document
    // when the word of the selector is the verdict, so a query that the driver could not run in
    // the document (the document is being replaced: it matches nothing either way) is never
    // taken for an answer. A driver without the engine refuses the selector itself (an unknown
    // engine), and the check fails at once (FrameCheckException).
    private const string Script = """
        {
          query(root, word) {
            return this.queryAll(root, word)[0] || null;
          },
          queryAll(root, word) {
            let verdict = 'no';
            try {
              const own = self.origin;
              const page = top.origin;
              if (typeof own === 'string' && own !== 'null' && own === page) {
                verdict = 'yes';
              }
            } catch {
              verdict = 'no';
            }
            if (verdict !== word) {
              return [];
            }
            const held = root.ownerDocument || root;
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
