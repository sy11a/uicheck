using Microsoft.AspNetCore.Http;

namespace Uicheck.Fixture;

// The labs of pages that need no state of the server: the tabs lab, the frames lab, then the calls lab.
internal static class PageLabs
{
    // The page of a lab, and true; false for any other request.
    internal static async Task<bool> HandleAsync(HttpContext context)
    {
        return await TabsLab.HandleAsync(context).ConfigureAwait(false)
            || await FramesLab.HandleAsync(context).ConfigureAwait(false)
            || await CallsLab.HandleAsync(context).ConfigureAwait(false);
    }
}
