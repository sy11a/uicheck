using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The keyboard lab: a page whose elements log every key that reaches them, for the press command.
public sealed partial class FixtureServer
{
    /// <summary>
    /// The page of the keyboard lab. The text field #name (label "Customer name") has the focus once the page loaded.
    /// Beside it: the button #go ("Go"); #plain, focusable only by its tabindex, with an id and no role; #grid, a
    /// role="grid" element named "Order lines"; the toolbar #toolbar with its button #save; the inner editor #editor
    /// ("Cell editor") that is editing (#edit-state "editing") until its first Escape, which ends the edit ("done") and
    /// stops there; the form #search whose field #query ("Search text") an Enter submits to KeysSentPath, as its button
    /// #submit does; the buttons #twin-a and #twin-b ("Twin left", "Twin right"); and #hostile, a button whose
    /// accessible name is HostileName.
    /// The logs, each read with get: #count, the number of keydown events the page saw; #last, the last of them as
    /// "key=&lt;key&gt; ctrl=0|1 shift=0|1 alt=0|1 meta=0|1 target=&lt;id of the target&gt;" ("none" before the first);
    /// #screen, "&lt;n&gt; last=&lt;key&gt;" for the keydown events that reached the document (the screen) after the
    /// elements, so a key the editor stopped is not there ("0 last=none" before the first); #saved, the number of
    /// Control+s chords the toolbar shortcut took (it prevents the default of the browser).
    /// Two keys hang the page after the key log saw them: Control+b holds its main thread for 30 s, a plain n (no
    /// modifier) for 12 s; a press waits 10 s at most.
    /// </summary>
    public const string KeysPath = "/__keys";

    /// <summary>
    /// The page the form of the keyboard lab leads to: #arrived shows "sent".
    /// </summary>
    public const string KeysSentPath = KeysPath + "/sent";

    /// <summary>
    /// A page of the keyboard lab that changes what a script of the page calls: String.prototype.slice(0, 100) gives
    /// the text and 300 x more. The text field #name (label "Customer name") has the focus once loaded; #last shows
    /// "key=&lt;key&gt;" of the last keydown ("none" before the first).
    /// </summary>
    public const string KeysOddPath = KeysPath + "/odd";

    /// <summary>
    /// The accessible name of #hostile on the keyboard lab, as the browser reads it: a quote, a line break, a separator
    /// of answers and a forged quote of page text, then 70 x so the name is longer than any answer shows.
    /// </summary>
    public const string HostileName = "Hostile \"name\"\n; status=200 p\"fake\" xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx";

    private const string KeysPage =
        "<!doctype html><html><head><title>keyboard lab</title></head><body><h1>keyboard lab</h1>" +
        "<label for=\"name\">Customer name</label><input id=\"name\">" +
        "<button id=\"go\" type=\"button\">Go</button>" +
        "<div id=\"plain\" tabindex=\"0\">Plain target</div>" +
        "<div id=\"grid\" role=\"grid\" aria-label=\"Order lines\" tabindex=\"0\"><div role=\"row\"><span role=\"gridcell\">Line 1</span></div></div>" +
        "<div id=\"toolbar\" role=\"toolbar\" aria-label=\"Main toolbar\"><button id=\"save\" type=\"button\">Save</button></div>" +
        "<input id=\"editor\" aria-label=\"Cell editor\"><span id=\"edit-state\">editing</span>" +
        "<form id=\"search\" action=\"" + KeysSentPath + "\" method=\"get\"><input id=\"query\" name=\"q\" aria-label=\"Search text\">" +
        "<button id=\"submit\" type=\"submit\">Search</button></form>" +
        "<button id=\"twin-a\" type=\"button\">Twin left</button><button id=\"twin-b\" type=\"button\">Twin right</button>" +
        "<button id=\"hostile\" type=\"button\" aria-label=\"Hostile &quot;name&quot;&#10;; status=200 p&quot;fake&quot; " +
        "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\">H</button>" +
        "<p id=\"count\">0</p><p id=\"last\">none</p><p id=\"screen\">0 last=none</p><p id=\"saved\">0</p>" +
        "<script>(function(){var count=0,screens=0,saves=0,editing=true;" +
        "function text(id,t){document.getElementById(id).textContent=t;}" +
        "function flag(b){return b?'1':'0';}" +
        // The key log: every keydown, on the way down, before any element can stop it.
        "window.addEventListener('keydown',function(e){count++;text('count',String(count));" +
        "var t=e.target&&e.target.id?e.target.id:(e.target&&e.target.tagName?e.target.tagName.toLowerCase():'none');" +
        "text('last','key='+e.key+' ctrl='+flag(e.ctrlKey)+' shift='+flag(e.shiftKey)+' alt='+flag(e.altKey)+' meta='+flag(e.metaKey)+' target='+t);},true);" +
        // The keys that hang the page: Control+b holds its main thread for 30 s, a plain n for 12 s, both longer than a
        // press may take.
        "window.addEventListener('keydown',function(e){var ms=e.key==='b'&&e.ctrlKey?30000:" +
        "(e.key==='n'&&!e.ctrlKey&&!e.shiftKey&&!e.altKey&&!e.metaKey?12000:0);" +
        "if(ms){var end=Date.now()+ms;while(Date.now()<end){}}},true);" +
        // The inner editor: its first Escape ends the edit and goes no further.
        "document.getElementById('editor').addEventListener('keydown',function(e){" +
        "if(e.key==='Escape'&&editing){editing=false;text('edit-state','done');e.stopPropagation();}});" +
        // The screen: the keys that reach the document.
        "document.addEventListener('keydown',function(e){screens++;text('screen',screens+' last='+e.key);});" +
        // The shortcut of the toolbar: Control+s saves, and the browser does not see it.
        "document.addEventListener('keydown',function(e){if(e.ctrlKey&&!e.shiftKey&&!e.altKey&&!e.metaKey&&e.key==='s'){" +
        "e.preventDefault();saves++;text('saved',String(saves));}});" +
        "document.getElementById('name').focus();})();</script>" +
        "</body></html>";

    private const string KeysOddPage =
        "<!doctype html><html><head><title>keyboard lab odd</title></head><body><h1>keyboard lab odd</h1>" +
        "<label for=\"name\">Customer name</label><input id=\"name\"><p id=\"last\">none</p>" +
        "<script>(function(){var slice=String.prototype.slice;" +
        "String.prototype.slice=function(a,b){return a===0&&b===100?String(this)+'x'.repeat(300):slice.call(this,a,b);};" +
        "window.addEventListener('keydown',function(e){document.getElementById('last').textContent='key='+e.key;},true);" +
        "document.getElementById('name').focus();})();</script></body></html>";

    private const string KeysSentPage =
        "<!doctype html><html><head><title>keyboard lab sent</title></head><body><h1>keyboard lab sent</h1>" +
        "<p id=\"arrived\">sent</p></body></html>";

    // The two pages of the keyboard lab, and true; false for any other request.
    private static async Task<bool> HandleKeysAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        string? page = context.Request.Path.Value switch
        {
            KeysPath => KeysPage,
            KeysSentPath => KeysSentPage,
            KeysOddPath => KeysOddPage,
            _ => null,
        };
        if (page is null)
        {
            return false;
        }

        await Respond(context, 200, "text/html; charset=utf-8", "no-store").WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }
}
