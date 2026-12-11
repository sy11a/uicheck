using System.Text;
using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The pages of the menus lab (FixtureServer.MenuClickPath and its neighbours).
internal static class MenusLab
{
    // The menu of the page is built from a tree: t is the text of the item, k the key a leaf shows in #hit (the text when
    // none), c the submenu (a node without it is a leaf), h hides the item, a makes it a link. A submenu shows on a click
    // of its parent (mode click: it stays open) or while the pointer is over it (mode hover).
    private const string Script =
        "(function(){var hit=document.getElementById('hit');" +
        "function build(nodes,host,path){nodes.forEach(function(n){" +
        "var d=document.createElement('div');d.className='n';" +
        "var b=document.createElement(n.a?'a':'button');if(n.a){b.href='#';}else{b.type='button';}" +
        "b.textContent=n.t;if(n.h){b.style.display='none';}d.appendChild(b);" +
        "var key=path+(path?'/':'')+(n.k||n.t);" +
        "if(n.c){var s=document.createElement('div');s.className='sub';d.appendChild(s);build(n.c,s,key);" +
        "if(MODE==='click'){b.addEventListener('click',function(){d.classList.add('open');});}}" +
        "else{b.addEventListener('click',function(){hit.textContent=key;});}" +
        "host.appendChild(d);});}" +
        "build(TREE,document.getElementById('menu'),'');})();";

    private const string Style =
        "<style>.sub{display:none;margin-left:16px}.n.open>.sub{display:block}" +
        ".hover .n:hover>.sub{display:block}</style>";

    private const string ReportTree =
        "[{t:'File',c:[{t:'Open'},{t:'Recent',c:[{t:'Report'},{t:'Budget'}]}]}," +
        "{t:'Edit',c:[{t:'Undo'}]},{t:'Void',c:[]},{t:'Secret',h:1},{t:'Help',a:1}]";

    private const string DupTree =
        "[{t:'Reports',c:[{t:'Reports',k:'Inner'},{t:'Export',k:'Export1'},{t:'Export',k:'Export2'}]},{t:'Help',a:1}]";

    private const string SiteTree = "[{t:'Site',c:[{t:'Home'}]}]";

    private const string ScreenTree = "[{t:'Screen',c:[{t:'Save'}]}]";

    private static readonly string _frameTop =
        Page("framed", "click", SiteTree, "<iframe id=\"main\" src=\"" + FixtureServer.MenuInnerPath + "\"></iframe>");

    // The page of the lab, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        string? page = context.Request.Path.Value switch
        {
            FixtureServer.MenuClickPath => Page("click", "click", ReportTree),
            FixtureServer.MenuHoverPath => Page("hover", "hover", ReportTree),
            FixtureServer.MenuDupClickPath => Page("dup click", "click", DupTree),
            FixtureServer.MenuDupHoverPath => Page("dup hover", "hover", DupTree),
            FixtureServer.MenuFramedPath => _frameTop,
            FixtureServer.MenuInnerPath => Page("inner", "click", ScreenTree),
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

    private static string Page(string title, string mode, string tree, string more = "")
    {
        return "<!doctype html><html><head><title>menu " + title + "</title>" + Style + "</head>" +
            "<body class=\"" + mode + "\"><div id=\"menu\"></div><p id=\"hit\">none</p>" + more +
            "<script>var MODE='" + mode + "',TREE=" + tree + ";" + Script + "</script></body></html>";
    }
}
