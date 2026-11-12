using Microsoft.Playwright;

namespace Uicheck.Core.Host;

/// <summary>
/// One request of the page and its answer: the table of the network of a session
/// (decision 0002 B7). A request that is still on its way is in the table as well, and
/// it waits there for its answer. The body of the response is read only when a command
/// asks for it.
/// </summary>
/// <param name="Method">The method of the request.</param>
/// <param name="Url">The URL of the request.</param>
/// <param name="Status">The status of the answer; zero while the request is on its way.</param>
/// <param name="ResourceType">The kind of the resource of the request.</param>
/// <param name="Response">The answer of the browser; null while the request is on its way.</param>
/// <param name="Done">The task that ends when the request gets its answer or fails.</param>
[CLSCompliant(false)]
public sealed record NetEntry(
    string Method,
    Uri Url,
    int Status,
    string ResourceType,
    IResponse? Response,
    Task Done)
{
    /// <summary>
    /// Tells whether the request is still on its way: it has no answer yet.
    /// </summary>
    public bool Pending => Response is null;
}
