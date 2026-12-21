using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The labs of pages that need no state of the server: the tabs lab, the frames lab, then the calls lab.
internal static class PageLabs
{
    // The page of a lab, and true; false for any other request.
    // The shell of a stand at its root (/Main) is a page of the frames lab while mainShell is on.
    internal static async Task<bool> HandleAsync(HttpContext context, bool mainShell)
    {
        return (mainShell && await FramesLab.HandleMainAsync(context).ConfigureAwait(false))
            || await TabsLab.HandleAsync(context).ConfigureAwait(false)
            || await FramesLab.HandleAsync(context).ConfigureAwait(false)
            || await CallsLab.HandleAsync(context).ConfigureAwait(false)
            || await ReadsLab.HandleAsync(context).ConfigureAwait(false)
            || await ShotsLab.HandleAsync(context).ConfigureAwait(false)
            || await MenusLab.HandleAsync(context).ConfigureAwait(false)
            || await UiStateLabs.HandleAsync(context).ConfigureAwait(false);
    }
}
