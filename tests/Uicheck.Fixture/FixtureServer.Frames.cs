namespace Uicheck.Fixture;

// The frames lab: pages that hold frames of every kind the frame command meets (a plain one, nested ones, one id twice,
// one of another origin, frames inside a frame of another origin, a blob, an empty document with a fragment, one that
// moves to another origin a while after a click, one whose document names itself, one that comes late, one whose
// document never loads, one removed and put back, an object and an embed that hold documents, sandboxed ones, one whose
// document comes with a sandbox from the server, one of another origin that empties itself, one that seals itself,
// pages whose own script lies about the documents of their frames, frames whose documents never load though the tool may
// not read them) and buttons that remove, navigate and replace them. Its pages are served by FramesLab.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The top page of the frames lab: #who shows "top", #count a number #bump ("Top bump") raises by one, #last the key
    /// of the last keydown in the page, #name is a text field ("Top name") and #box a block of 50x20 px. It holds
    /// iframe#x (name "xn") with the document FramesDocPath + "x". #remove removes iframe#x; #swap replaces it with a new
    /// iframe#x (name "xn") of the document "swapped".
    /// </summary>
    public const string FramesPath = "/__frames";

    /// <summary>
    /// The document of a frame, the path and a name (letters and digits, at most 16, in lower case; anything else is
    /// "x"): #who shows "doc " and the name, #count a number #bump ("Doc bump") raises by one, #last the key of the last
    /// keydown in the document, #name is a text field ("Doc name") and #box a block of 123x45 px. #next navigates the
    /// frame to the document "next"; #away navigates it to the document "away" on http://localhost:&lt;the same port&gt;
    /// (another origin than 127.0.0.1 for the browser); #leave removes the frame element of the document 2 s later. On
    /// the page that holds the frame: #push does history.pushState to FramesPushedPath (the document of the page stays),
    /// #reload reloads the page, #go sends it to FramesMovedPath (a redirect back to FramesPath), #jump sends it to
    /// FramesPath + "?jumped" (a new document without a redirect).
    /// </summary>
    public const string FramesDocPath = FramesPath + "/doc/";

    /// <summary>
    /// Two frames deep: #who shows "nest"; iframe#outer (FramesOuterPath) holds iframe#inner (name "deep", the document
    /// "deep"); after it an iframe without id and name of the document "anon".
    /// </summary>
    public const string FramesNestPath = FramesPath + "/nest";

    /// <summary>
    /// The page inside iframe#outer of FramesNestPath: #who shows "outer"; iframe#inner (name "deep") of the document
    /// "deep".
    /// </summary>
    public const string FramesOuterPath = FramesPath + "/outer";

    /// <summary>
    /// One id twice: #who shows "twice"; iframe#dup of the document "first", then iframe#dup of the document "second".
    /// #add puts a third iframe#dup (the document "third") before both, the first in the order of the page and the last
    /// attached.
    /// </summary>
    public const string FramesTwicePath = FramesPath + "/twice";

    /// <summary>
    /// A frame of another origin: #who shows "far"; iframe#near of the document "near" (this origin), then iframe#far of
    /// the document "far" on http://localhost:&lt;the same port&gt;.
    /// </summary>
    public const string FramesFarPath = FramesPath + "/far";

    /// <summary>
    /// A frame that comes late: #who shows "late"; 1.5 s after the script runs, iframe#late of the document "late" is
    /// put into the page.
    /// </summary>
    public const string FramesLatePath = FramesPath + "/late";

    /// <summary>
    /// A frame whose document never loads: #who shows "slow"; once the page loaded, iframe#slow of FramesHangPath is put
    /// into it.
    /// </summary>
    public const string FramesSlowPath = FramesPath + "/slow";

    /// <summary>
    /// A document whose response never finishes: the headers and its start (#who shows "hang") come at once, the rest
    /// never (the server holds the response for a minute at most, or until the browser goes away).
    /// </summary>
    public const string FramesHangPath = FramesPath + "/hang";

    /// <summary>
    /// A redirect (302) to FramesPath.
    /// </summary>
    public const string FramesMovedPath = FramesPath + "/moved";

    /// <summary>
    /// The URL #push of a document gives the page that holds it with history.pushState; the server does not serve it.
    /// </summary>
    public const string FramesPushedPath = FramesPath + "/pushed";

    /// <summary>
    /// A race of a new document of the page with a switch into a frame: #who shows "race old"; iframe#x (name "xn") of
    /// the document "old". #go sends the page at once to FramesRaceNewPath with the query of this page (?s=&lt;ms&gt; holds
    /// the new document back that long at the server).
    /// </summary>
    public const string FramesRacePath = FramesPath + "/race";

    /// <summary>
    /// The page #go of FramesRacePath leads to: #who shows "race new"; iframe#x (name "xn") of the document "new". The
    /// query s=&lt;ms&gt; (0 to 3000) makes the server answer that many milliseconds late.
    /// </summary>
    public const string FramesRaceNewPath = FramesPath + "/race-new";

    /// <summary>
    /// A frame element removed and put back: #who shows "remount"; once the page loaded, iframe#x (name "xn") of
    /// FramesHangPath is put into it (its document never loads). #remount replaces it 1 s later with a new iframe#x
    /// (name "xn") of the document "remounted"; #drop removes it 1 s later for good.
    /// </summary>
    public const string FramesRemountPath = FramesPath + "/remount";

    /// <summary>
    /// The page that holds FramesHolderPath: #who shows "holders"; iframe#h of FramesHolderPath.
    /// </summary>
    public const string FramesHoldersPath = FramesPath + "/holders";

    /// <summary>
    /// A document with elements that hold documents of their own: #who shows "holder", #last the key of the last keydown
    /// in the document; object#obj (the document "object") and embed#emb (the document "embed"), both focusable.
    /// #focus-object and #focus-embed put the focus on them.
    /// </summary>
    public const string FramesHolderPath = FramesPath + "/holder";

    /// <summary>
    /// Frames inside a frame of another origin: #who shows "scope"; iframe#dup of the document "mine" (this origin), then
    /// iframe#walled of FramesWalledPath on http://localhost:&lt;the same port&gt;, whose frames are attached after #dup.
    /// </summary>
    public const string FramesScopePath = FramesPath + "/scope";

    /// <summary>
    /// The page inside iframe#walled of FramesScopePath: #who shows "walled"; iframe#dup of the document "theirs",
    /// iframe#only (name "hidden") of the document "only", iframe#inblank whose document is its own text (srcdoc, #who
    /// shows "srcdoc") and iframe#inempty without a document of its own (about:blank).
    /// </summary>
    public const string FramesWalledPath = FramesPath + "/walled";

    /// <summary>
    /// A frame of a blob, whose document takes the origin of the page: #who shows "inherit"; iframe#blob of a blob the
    /// page made (#who shows "blob").
    /// </summary>
    public const string FramesInheritPath = FramesPath + "/inherit";

    /// <summary>
    /// A frame of an empty document with a fragment next to a plain one: #who shows "hashed"; iframe#plain of the
    /// document "plain", then the page puts in iframe#hashed of about:blank#x and writes #who "blank" into it once it
    /// loaded. The driver gets no script context for the document of iframe#hashed: a read in it never ends.
    /// </summary>
    public const string FramesHashedPath = FramesPath + "/hashed";

    /// <summary>
    /// A frame that moves to another origin: #who shows "move"; iframe#m (name "mn") of FramesMoverPath.
    /// </summary>
    public const string FramesMovePath = FramesPath + "/move";

    /// <summary>
    /// The document of iframe#m of FramesMovePath: #who shows "mover"; 1 s after a click on #later it navigates to
    /// FramesElsewherePath on http://localhost:&lt;the same port&gt;. It has no #there.
    /// </summary>
    public const string FramesMoverPath = FramesPath + "/mover";

    /// <summary>
    /// The document FramesMoverPath moves to: #who shows "elsewhere"; #there shows "there".
    /// </summary>
    public const string FramesElsewherePath = FramesPath + "/elsewhere";

    /// <summary>
    /// Frames whose documents name themselves: #who shows "named"; iframe#r (name "rn") and iframe#r2 (no name), each of
    /// FramesRenamePath.
    /// </summary>
    public const string FramesNamedPath = FramesPath + "/named";

    /// <summary>
    /// A document that sets window.name to "self", then replaces itself with the document "renamed".
    /// </summary>
    public const string FramesRenamePath = FramesPath + "/rename";

    /// <summary>
    /// A frame whose document keeps the main thread busy: #who shows "busy"; iframe#b of FramesBusyDocPath.
    /// </summary>
    public const string FramesBusyPath = FramesPath + "/busy";

    /// <summary>
    /// The document of iframe#b of FramesBusyPath: #who shows "busy doc"; iframe#inb of the document "inb". 300 ms after
    /// a click on #block a script runs for 3 s without a pause; after a click on #freeze, for 8 s. Meanwhile no script of
    /// the page, nor of any frame on its origin, runs.
    /// </summary>
    public const string FramesBusyDocPath = FramesPath + "/busy-doc";

    /// <summary>
    /// A frame whose document will not tell where its focus is: #who shows "odd"; iframe#o of FramesOddDocPath.
    /// </summary>
    public const string FramesOddPath = FramesPath + "/odd";

    /// <summary>
    /// The document of iframe#o of FramesOddPath: #who shows "odd doc", #last the key of the last keydown in the
    /// document, #name is a text field ("Odd name"); its document.hasFocus throws.
    /// </summary>
    public const string FramesOddDocPath = FramesPath + "/odd-doc";

    /// <summary>
    /// Sandboxed frames: #who shows "sandbox"; iframe#sbsrc (sandbox, no flags) whose document is its own text (srcdoc,
    /// #who shows "sandboxed srcdoc"); iframe#sbsame (sandbox, no flags) of the document "sbsame"; iframe#sbscript
    /// (sandbox="allow-scripts") of the document "sbscript"; iframe#sballow (sandbox="allow-same-origin") of the document
    /// "sballow"; iframe#csp of FramesCspPath; iframe#sbnest (sandbox, no flags) of FramesOuterPath; iframe#holder of
    /// FramesSandboxHolderPath. Every document is of this origin.
    /// </summary>
    public const string FramesSandboxPath = FramesPath + "/sandbox";

    /// <summary>
    /// The document "csp" (as FramesDocPath + "csp") served with the header Content-Security-Policy: sandbox
    /// allow-scripts: the browser gives it an origin of its own.
    /// </summary>
    public const string FramesCspPath = FramesPath + "/csp";

    /// <summary>
    /// The page inside iframe#holder of FramesSandboxPath: #who shows "sandbox holder"; iframe#sbinner (sandbox, no
    /// flags) whose document is its own text (srcdoc, #who shows "inner srcdoc"), then iframe#plaininner of the document
    /// "plaininner".
    /// </summary>
    public const string FramesSandboxHolderPath = FramesPath + "/sandbox-holder";

    /// <summary>
    /// An object and an embed that hold frames: #who shows "embeds"; object#hobj and embed#hemb, each of FramesOuterPath
    /// (iframe#inner, name "deep", of the document "deep").
    /// </summary>
    public const string FramesEmbedsPath = FramesPath + "/embeds";

    /// <summary>
    /// An object and an embed whose documents the page may not reach though their URLs read about:blank: #who shows
    /// "blank holders"; the page puts in object#bobj of FramesBlankingPath + "?n=obj" and embed#bemb of
    /// FramesBlankingPath + "?n=emb", both on http://localhost:&lt;the same port&gt; (each names its window, then empties
    /// itself 500 ms after it loaded), then iframe#writer of FramesBlankWriterPath on that origin.
    /// </summary>
    public const string FramesBlankHoldersPath = FramesPath + "/blank-holders";

    /// <summary>
    /// A document that writes into every empty document of its origin among the frames of its parent: every 100 ms,
    /// each such frame at about:blank without a #who gets #who "blank &lt;n&gt;" and iframe#in&lt;n&gt; (name
    /// "inn&lt;n&gt;", no document of its own) whose #who shows "deep &lt;n&gt;"; &lt;n&gt; is the window name of the
    /// frame, or its index in the frames of the parent when it has none. #who shows "writer".
    /// </summary>
    public const string FramesBlankWriterPath = FramesPath + "/blank-writer";

    /// <summary>
    /// A frame of another origin that empties itself: #who shows "blanked"; iframe#gone2blank of FramesBlankingPath on
    /// http://localhost:&lt;the same port&gt;.
    /// </summary>
    public const string FramesBlankedPath = FramesPath + "/blanked";

    /// <summary>
    /// A document that navigates itself to about:blank 500 ms after it loaded: #who shows "blanking". The empty document
    /// stays on the origin of this one. With the query n=&lt;letters&gt; it first sets window.name to those letters.
    /// </summary>
    public const string FramesBlankingPath = FramesPath + "/blanking";

    /// <summary>
    /// A frame that turns unreachable on a click: #who shows "turn"; iframe#t (name "tn") of FramesTurnerPath.
    /// </summary>
    public const string FramesTurnPath = FramesPath + "/turn";

    /// <summary>
    /// The document of iframe#t of FramesTurnPath: #who shows "turner". #seal sets the attribute sandbox (no flags) on
    /// the frame element of the document and navigates the frame to the document "sealed": that document is of this
    /// origin by its URL, sandboxed by the browser. #fade navigates the frame to FramesBlankingPath on
    /// http://localhost:&lt;the same port&gt;, which empties itself 500 ms later.
    /// </summary>
    public const string FramesTurnerPath = FramesPath + "/turner";

    /// <summary>
    /// A page whose own script lies about the documents of its iframes: #who shows "liar"; before any frame, the script
    /// of the page makes contentDocument of every iframe element give the document of the page. iframe#liar (sandbox, no
    /// flags) of the document "liar", iframe#truth of the document "truth" and iframe#plainsrc whose document is its own
    /// text (srcdoc, #who shows "plain srcdoc"). Every document is of this origin by its URL.
    /// </summary>
    public const string FramesLiarPath = FramesPath + "/liar";

    /// <summary>
    /// A document the server sends with the header Content-Security-Policy: sandbox allow-scripts (the browser gives it
    /// an origin of its own): #who shows "csp holder"; its own script makes contentDocument of every iframe element give
    /// its document, then iframe#liar whose document is its own text (srcdoc, #who shows "liar srcdoc"), sandboxed as
    /// this document is.
    /// </summary>
    public const string FramesCspHolderPath = FramesPath + "/csp-holder";

    /// <summary>
    /// A page whose own script replaces its list of frames: #who shows "liar frames"; embed#holder of
    /// FramesCspHolderPath (a document the server sandboxes, which holds iframe#liar), then the script of the page
    /// replaces window.frames with a list of one window whose frameElement is embed#holder and whose document is the
    /// document of the page.
    /// </summary>
    public const string FramesLiarFramesPath = FramesPath + "/liar-frames";

    /// <summary>
    /// A page whose own script gives a window of its frames a false frame element: #who shows "liar element";
    /// embed#holder of FramesCspHolderPath (a document the server sandboxes, which holds iframe#liar) and iframe#decoy of
    /// the document "decoy"; the script of the page makes frameElement of the window of iframe#decoy give embed#holder,
    /// once it loaded and every 100 ms.
    /// </summary>
    public const string FramesLiarElementPath = FramesPath + "/liar-element";

    /// <summary>
    /// A page whose own script lies about the document of a frame of another origin that empties itself: #who shows
    /// "liar blank"; the script of the page makes contentDocument of every iframe element give the document of the page,
    /// then puts in iframe#liar of FramesBlankingPath on http://localhost:&lt;the same port&gt;, which navigates itself
    /// to about:blank 500 ms after it loaded.
    /// </summary>
    public const string FramesLiarBlankPath = FramesPath + "/liar-blank";

    /// <summary>
    /// Frames whose documents never load, though the tool may not read them: #who shows "unloaded"; once the page
    /// loaded, it puts in iframe#farhang of FramesHangPath on http://localhost:&lt;the same port&gt; (another origin),
    /// and iframe#sbhang (sandbox, no flags) of FramesHangPath on this origin.
    /// </summary>
    public const string FramesUnloadedPath = FramesPath + "/unloaded";

    /// <summary>
    /// A frame whose document lies about its own origin: #who shows "self lie"; iframe#selfie of FramesSelfLiarPath.
    /// </summary>
    public const string FramesSelfLiePath = FramesPath + "/self-lie";

    /// <summary>
    /// The document of iframe#selfie of FramesSelfLiePath, of this origin: #who shows "self liar"; its own script makes
    /// window.origin give "null" and replaces self with an object whose origin is "null", as a document on an opaque
    /// origin would read them.
    /// </summary>
    public const string FramesSelfLiarPath = FramesPath + "/self-liar";

    /// <summary>
    /// A frame that reloads itself while a region of it changes: #who shows "tick"; iframe#k (name "kn") of
    /// FramesTickerPath.
    /// </summary>
    public const string FramesTickPath = FramesPath + "/tick";

    /// <summary>
    /// The document of iframe#k of FramesTickPath: #who shows "ticker", #tick a number. #start makes #tick count up every
    /// 40 ms and reloads the document (the same URL) 1.5 s later; the reloaded document counts nothing until #start again.
    /// </summary>
    public const string FramesTickerPath = FramesPath + "/ticker";

    /// <summary>
    /// A page whose names say fence: #who shows "fence top"; an element with the id "fence", iframe#fencing (name
    /// "fence") of the document "fenceling", and iframe#fx of FramesFenceDocPath.
    /// </summary>
    public const string FramesFencePath = FramesPath + "/fence";

    /// <summary>
    /// The document of iframe#fx of FramesFencePath, of this origin: #who shows "fence doc"; an element with the id
    /// "fence" and iframe#inner (name "fence") of the document "fenceinner".
    /// </summary>
    public const string FramesFenceDocPath = FramesPath + "/fence-doc";

    /// <summary>
    /// A page that tries a fenced frame: #who shows "fenced"; a fencedframe element whose script tries to load the
    /// document "fenced" of this origin in it (a config made with new FencedFrameConfig, then the src attribute), and
    /// #tried says how the try ended: "ctor made" or "ctor refused", then " src" when the src attribute took. iframe#plain
    /// holds the document "plain".
    /// </summary>
    public const string FramesFencedPath = FramesPath + "/fenced";

    /// <summary>
    /// A frame that loads new documents on clicks: #who shows "trip"; iframe#t (name "tn") of FramesTripperPath.
    /// </summary>
    public const string FramesTripPath = FramesPath + "/trip";

    /// <summary>
    /// The document of iframe#t of FramesTripPath: #who shows "tripper", #loads the number of documents the frame loaded
    /// so far (kept in the session storage of the origin), #last the key of the last keydown in the document, #name is a
    /// text field ("Tripper name"). #trip sends the frame to FramesTripAwayPath on http://localhost:&lt;the same port&gt;
    /// (another origin), which sends it back to this URL at once; #again loads this URL again; #later sends the frame to
    /// the document "next" 300 ms after the click.
    /// </summary>
    public const string FramesTripperPath = FramesPath + "/tripper";

    /// <summary>
    /// A document that replaces itself at once with the URL its query names (to=&lt;the URL&gt;): #who shows "trip away".
    /// </summary>
    public const string FramesTripAwayPath = FramesPath + "/trip-away";

    /// <summary>
    /// The shell of a site that shows its screen in a frame, the path and a screen id (capital letters and digits, at
    /// most 16): #who shows "shell", #shell-menu is a button of the shell alone ("Shell menu"), iframe#main (no name)
    /// holds the screen itself, /Scripts/Screens/&lt;id&gt;.html. #shell-drop removes iframe#main 1.5 s later. The URL
    /// of the shell names no screen.
    /// </summary>
    public const string FramesShellPath = FramesPath + "/shell/";

    /// <summary>
    /// The path of the shell as a stand serves it at its root: /Main?ScreenId=&lt;id&gt;. It is served only while
    /// <see cref="ServesMainShell"/> is true (a fixture answers 404 for it otherwise): the page of the frames shell for
    /// the id of the query, with iframe#main holding /Scripts/Screens/&lt;id&gt;.html; 404 for a query without a plain id.
    /// </summary>
    public const string MainShellPath = "/Main";

    /// <summary>
    /// Whether the fixture serves <see cref="MainShellPath"/>; false until a test turns it on.
    /// </summary>
    public bool ServesMainShell { get; set; }
}
