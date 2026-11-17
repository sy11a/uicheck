using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Uicheck.Fixture;

// Fake Modern UI screens that build themselves after their page loaded, the way a real screen does (issue #134): the
// body is a script application (aurelia-app), a splash "Screen is loading..." shows at once, the empty containers of
// the screen (wg-container) come in the middle of the build and are filled when it ends, and only then the splash
// goes. The splash is a status named by its text, so a find sees it while it shows. The content is the one of SO301000
// (view Order, grid Details), and so is the wrapper.
//
// - LD301000 builds itself after the build delay of the server;
// - LD302000 never ends its build: the containers come, the splash stays;
// - LD303000 is not a script application: a splash that never goes and no container, but its content is there at once.
//
// They are served at /screen/<id> with the wrapper at /ui/wrappers/<id>, and in the shapes of a real site in the
// virtual directory /AcuDemo (issue #129): /AcuDemo/Scripts/Screens/<id>.html, /AcuDemo/(W(<n>))/Scripts/Screens/<id>.html
// and the wrapper /AcuDemo/ui/wrappers/<id>. VD301000 builds itself like LD301000 and is served in the virtual
// directory only: its wrapper is not at /ui/wrappers/VD301000.
internal static partial class LoadingScreen
{
    public const string DelayedId = "LD301000";
    public const string StuckId = "LD302000";
    public const string PlainId = "LD303000";
    public const string VirtualOnlyId = "VD301000";
    public const string VirtualDirectory = "/AcuDemo";

    // The text of the splash, as a real screen shows it.
    public const string SplashText = "Screen is loading...";

    private const string WrapperPrefix = "/ui/wrappers/";
    private const string ScreenPrefix = "/screen/";

    [GeneratedRegex(@"^/AcuDemo(/\(W\([0-9]{1,3}\)\))?/Scripts/Screens/(?<id>[A-Z0-9]+)\.html$", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VirtualPagePath { get; }

    // The page or the wrapper of a path: the body and its content type, or null when the path is not one of these
    // screens.
    public static (string Body, string ContentType)? Serve(string path, TimeSpan buildDelay)
    {
        if (path.StartsWith(VirtualDirectory + WrapperPrefix, StringComparison.Ordinal))
        {
            return IsVirtualScreen(path[(VirtualDirectory + WrapperPrefix).Length..]) ? Wrapper() : null;
        }

        if (path.StartsWith(WrapperPrefix, StringComparison.Ordinal))
        {
            return IsRootScreen(path[WrapperPrefix.Length..]) ? Wrapper() : null;
        }

        if (path.StartsWith(ScreenPrefix, StringComparison.Ordinal))
        {
            string id = path[ScreenPrefix.Length..];
            return IsRootScreen(id) ? Page(id, buildDelay) : null;
        }

        Match page = VirtualPagePath.Match(path);
        return page.Success && IsVirtualScreen(page.Groups["id"].Value) ? Page(page.Groups["id"].Value, buildDelay) : null;
    }

    private static bool IsRootScreen(string id) => id is DelayedId or StuckId or PlainId;

    private static bool IsVirtualScreen(string id) => IsRootScreen(id) || id is VirtualOnlyId;

    private static ScreenDef Content => LabData.FindScreen("SO301000")!;

    private static (string, string) Wrapper() => (Content.WrapperJson(), "application/json");

    private static (string, string) Page(string id, TimeSpan buildDelay)
    {
        ScreenDef content = Content;
        string form = content.FieldsHtml();
        string grid = "<thead><tr>" + content.HeadersHtml() + "</tr></thead><tbody>" + content.RowsHtml() + "</tbody>";
        string head = "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>" + id
            + " - loading Modern UI screen</title><style>body{margin:0;padding:12px;font:13px/1.4 Arial,sans-serif}"
            + ".splash{position:fixed;inset:0;background:#fff;padding:40px}</style></head>";
        string formAttributes = "id=\"" + content.FormId + "\"";
        string gridAttributes = "id=\"" + content.GridContainerId + "\"";

        if (id is PlainId)
        {
            return (head + "<body data-screen=\"" + id + "\"><div class=\"splash\" role=\"status\" aria-label=\"" + SplashText + "\" style=\"position:static\">" + SplashText
                + "</div><fieldset " + formAttributes + ">" + form + "</fieldset><table " + gridAttributes + ">" + grid
                + "</table></body></html>", "text/html; charset=utf-8");
        }

        // The containers carry wg-container as a real screen does: View_Id.
        int delay = (int)Math.Clamp(buildDelay.TotalMilliseconds, 0, 600_000);
        string script = "(function(){var body=document.body;"
            + "var splash=document.createElement('div');splash.className='splash';splash.setAttribute('role','status');"
            + "splash.setAttribute('aria-label'," + JsonSerializer.Serialize(SplashText) + ");splash.textContent="
            + JsonSerializer.Serialize(SplashText) + ";body.appendChild(splash);"
            + "setTimeout(function(){"
            + "var f=document.createElement('fieldset');f.setAttribute('id'," + JsonSerializer.Serialize(content.FormId) + ");"
            + "f.setAttribute('wg-container'," + JsonSerializer.Serialize(content.View + "_" + content.FormId) + ");body.appendChild(f);"
            + "var g=document.createElement('table');g.setAttribute('id'," + JsonSerializer.Serialize(content.GridContainerId) + ");"
            + "g.setAttribute('wg-container'," + JsonSerializer.Serialize(content.GridId + "_" + content.GridContainerId) + ");body.appendChild(g);"
            + "}," + (delay / 2).ToString(CultureInfo.InvariantCulture) + ");"
            + (id is StuckId
                ? string.Empty
                : "setTimeout(function(){"
                    + "document.getElementById(" + JsonSerializer.Serialize(content.FormId) + ").innerHTML=" + JsonSerializer.Serialize(form) + ";"
                    + "document.getElementById(" + JsonSerializer.Serialize(content.GridContainerId) + ").innerHTML=" + JsonSerializer.Serialize(grid) + ";"
                    + "splash.style.display='none';},"
                    + delay.ToString(CultureInfo.InvariantCulture) + ");")
            + "})();";
        return (head + "<body aurelia-app=\"main\" data-screen=\"" + id + "\"><script>" + script + "</script></body></html>",
            "text/html; charset=utf-8");
    }
}
