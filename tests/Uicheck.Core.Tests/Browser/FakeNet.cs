using Microsoft.Playwright;

namespace Uicheck.Core.Tests.Browser;

// The frames, requests and responses of the network events of a fake context.
internal static class FakeNet
{
    // A top frame of a page (null: of no page yet), attached.
    public static FakeBag Frame(object? page)
    {
        (IFrame _, FakeBag bag) = FakeBag.Make<IFrame>();
        return bag.Set("Page", page).Set("ParentFrame", value: null).Set("IsDetached", value: false);
    }

    // A request of a frame.
    public static FakeBag Request(FakeBag frame, string url)
    {
        (IRequest _, FakeBag bag) = FakeBag.Make<IRequest>();
        return bag.Set("Frame", frame.Self).Set("Url", url).Set("Method", "GET").Set("ResourceType", "fetch").Set("IsNavigationRequest", value: false);
    }

    // A request whose frame cannot be read: reading it throws the failure of Playwright. A navigation request is the
    // document request of a page not reported yet (the first document of a popup); any other is a service worker's.
    public static FakeBag Frameless(string url, bool navigation)
    {
        (IRequest _, FakeBag bag) = FakeBag.Make<IRequest>();
        Type failure = Type.GetType("Microsoft.Playwright.PlaywrightException, Microsoft.Playwright", throwOnError: true)!;
        return bag.Get("Frame", () => throw (Exception)Activator.CreateInstance(failure, "the frame is gone")!)
            .Set("Url", url).Set("Method", "GET").Set("ResourceType", navigation ? "document" : "fetch")
            .Set("IsNavigationRequest", navigation).Set("RedirectedFrom", value: null);
    }

    // The next hop of a redirect of a document request whose frame cannot be read: it names the request it was
    // redirected from.
    public static FakeBag Redirected(FakeBag from, string url) => Frameless(url, navigation: true).Set("RedirectedFrom", from.Self);

    // The response of a request with a status.
    public static FakeBag Response(FakeBag request, int status = 200)
    {
        (IResponse _, FakeBag bag) = FakeBag.Make<IResponse>();
        return bag.Set("Request", request.Self).Set("Status", status);
    }
}
