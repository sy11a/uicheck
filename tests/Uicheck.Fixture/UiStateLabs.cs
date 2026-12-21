using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The pages of the state lab, the unload lab and the find labs (FixtureServer.StatePath and its neighbours).
internal static class UiStateLabs
{
    private const string Head = "<!doctype html><html><head><title>";

    // A click on a list item or a button writes its text into #hit.
    private const string Script =
        "<script>document.addEventListener('click',function(e){var t=e.target.closest('li,button');" +
        "if(t){document.getElementById('hit').textContent=t.textContent.trim();}});</script>";

    private static readonly string _state =
        Head + "state lab</title></head><body><h1>state lab</h1>" +
        "<input type=\"checkbox\" id=\"cb-off\" aria-label=\"Off box\" disabled>" +
        "<input type=\"checkbox\" id=\"cb-on\" aria-label=\"On box\" checked>" +
        "<input type=\"text\" id=\"ro\" aria-label=\"Fixed\" value=\"fixed\" readonly>" +
        "<input type=\"text\" id=\"rw\" aria-label=\"Free\" value=\"free\">" +
        "<div aria-readonly=\"true\"><input type=\"text\" id=\"in-ro-box\" aria-label=\"In read-only box\" value=\"open\"></div>" +
        "<div aria-disabled=\"true\"><input type=\"text\" id=\"in-off-box\" aria-label=\"In disabled box\" value=\"open\"></div>" +
        "<button type=\"button\" id=\"btn-off\" disabled>Off</button>" +
        "<button type=\"button\" id=\"btn-on\">On</button>" +
        "<select id=\"sel\" aria-label=\"Pick\"><option value=\"a\">Alpha</option><option value=\"b\">Beta</option></select>" +
        "<button type=\"button\" id=\"soon\" disabled>Soon</button>" +
        "<p id=\"hit\">none</p>" + Script +
        "<script>setTimeout(function(){document.getElementById('soon').disabled=false;}," +
        FixtureServer.StateEnableAfter.TotalMilliseconds.ToString(CultureInfo.InvariantCulture) + ");</script></body></html>";

    private const string UnloadPage =
        Head + "unload lab</title></head><body><h1>unload lab</h1><p id=\"who\">unload</p>" +
        "<button type=\"button\" id=\"dirty\">Make dirty</button>" +
        "<script>document.getElementById('dirty').addEventListener('click',function(){" +
        "window.onbeforeunload=function(e){e.preventDefault();e.returnValue='';return '';};});</script></body></html>";

    private const string NextPage =
        Head + "unload next</title></head><body><h1>next page</h1><p id=\"who\">next</p></body></html>";

    private const string ToolbarPage =
        Head + "toolbar find lab</title></head><body><h1>toolbar find lab</h1>" +
        "<ul id=\"toolbar\"><li>Modify</li><li>Remove</li></ul>" +
        "<ul id=\"menu\"><li>Export</li><li>Import</li></ul>" +
        "<div role=\"grid\" aria-label=\"Rows\">" +
        "<div role=\"presentation\"><ul><li>Modify note</li></ul></div>" +
        "<div role=\"presentation\"><ul><li>Modify date</li></ul></div></div>" +
        "<p id=\"hit\">none</p>" + Script + "</body></html>";

    private const string GridPage =
        Head + "grid find lab</title></head><body><h1>grid find lab</h1>" +
        "<div role=\"grid\" aria-label=\"Rows\">" +
        "<div role=\"presentation\"><ul><li>Zebra one</li></ul></div>" +
        "<div role=\"presentation\"><ul><li>Zebra two</li></ul></div></div>" +
        "<p id=\"hit\">none</p>" + Script + "</body></html>";

    // Items whose text sits in an element below them: the snapshot shows the text as a line right under the item.
    private const string ValuePage =
        Head + "value find lab</title></head><body><h1>value find lab</h1>" +
        "<ul><li><span>Archive</span></li><li><div>Duplicate</div></li></ul>" +
        "<p id=\"hit\">none</p>" + Script + "</body></html>";

    // The mouse over an element with an id writes the id into #hit; #late gets its title only then.
    private const string HoverPage =
        Head + "hover lab</title></head><body><h1>hover lab</h1>" +
        "<button type=\"button\" id=\"titled\" title=\"Save the document\">Titled</button>" +
        "<button type=\"button\" id=\"described\" aria-describedby=\"tip-gone tip-blank tip\">Described</button>" +
        "<button type=\"button\" id=\"both\" title=\"From the title\" aria-describedby=\"tip\">Both</button>" +
        "<button type=\"button\" id=\"bare\">Bare</button>" +
        "<button type=\"button\" id=\"dangling\" aria-describedby=\"tip-gone tip-blank\">Dangling</button>" +
        "<button type=\"button\" id=\"late\">Late</button>" +
        "<button type=\"button\" id=\"off\" title=\"Not allowed now\" disabled>Off</button>" +
        "<ul><li class=\"twin\" title=\"First twin\">one</li><li class=\"twin\" title=\"Second twin\">two</li></ul>" +
        "<div id=\"tip\" hidden>Opens the\n   list</div><div id=\"tip-blank\" hidden> </div>" +
        "<p id=\"hit\">none</p>" +
        "<script>document.addEventListener('mouseover',function(e){var t=e.target.closest('button');" +
        "if(!t){return;}document.getElementById('hit').textContent=t.id;" +
        "if(t.id==='late'){t.title='Shown on hover';}});</script></body></html>";

    // The page of a lab, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        string? page = context.Request.Path.Value switch
        {
            FixtureServer.StatePath => _state,
            FixtureServer.UnloadPath => UnloadPage,
            FixtureServer.UnloadNextPath => NextPage,
            FixtureServer.ToolbarFindPath => ToolbarPage,
            FixtureServer.GridFindPath => GridPage,
            FixtureServer.ValueFindPath => ValuePage,
            FixtureServer.HoverPath => HoverPage,
            _ => null,
        };
        if (page is null)
        {
            return false;
        }

        HttpResponse response = context.Response;
        response.StatusCode = 200;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        await response.WriteAsync(page, Encoding.UTF8, context.RequestAborted).ConfigureAwait(false);
        return true;
    }
}
