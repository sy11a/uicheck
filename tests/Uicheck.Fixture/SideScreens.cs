namespace Uicheck.Fixture;

// The screens served by classes of their own, in front of the server: the loading screens (LoadingScreen, GET only),
// the screen with real-shaped actions (ToolbarScreen, its page, its wrapper and the POSTs of its toolbar), the screen
// with actions in closed toolbar menus (MenuToolbarScreen, its page, its wrapper and the POSTs of its toolbar), the screen
// whose menus make their items on a click (DynamicMenuScreen, its page, its wrapper and the POSTs of its toolbar), the screen
// with real-shaped tabs and grids (TabScreen, GET only), the screen with real-shaped field controls (FieldValueScreen,
// GET only), the screen whose field wrappers hold a state or options (WrapperStateScreen, GET only), the screen whose
// fields carry validation messages (MessageScreen, GET only), the screen whose header container has no graph view
// (HeaderScreen, GET only) and the screen with the markup of a real grid (GridScreen, GET only).
internal static class SideScreens
{
    // The status, the body and the content type of a request, or null when no such screen has the path. The faults are
    // the switches of the site at the time of the request (ScreenFaults.None: none is on).
    public static (int Status, string Body, string ContentType)? Serve(string method, string path, TimeSpan buildDelay, ScreenFaults faults)
    {
        if (ToolbarScreen.Serve(method, path, faults) is { } toolbar)
        {
            return toolbar;
        }

        if (MenuToolbarScreen.Serve(method, path) is { } menus)
        {
            return menus;
        }

        if (DynamicMenuScreen.Serve(method, path) is { } dynamicMenus)
        {
            return dynamicMenus;
        }

        if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) && TabScreen.Serve(path, faults) is (string page, string type))
        {
            return (200, page, type);
        }

        if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
            && FieldValueScreen.Serve(path, faults) is (string fieldPage, string fieldType))
        {
            return (200, fieldPage, fieldType);
        }

        if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase) && ServeForm(path) is (string formPage, string formType))
        {
            return (200, formPage, formType);
        }

        return string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase)
            && LoadingScreen.Serve(path, buildDelay) is (string body, string contentType)
            ? (200, body, contentType)
            : null;
    }

    // The page or the wrapper of the screens that are forms of their own, or null.
    private static (string Body, string ContentType)? ServeForm(string path) =>
        WrapperStateScreen.Serve(path) ?? MessageScreen.Serve(path) ?? HeaderScreen.Serve(path) ?? GridScreen.Serve(path);
}
