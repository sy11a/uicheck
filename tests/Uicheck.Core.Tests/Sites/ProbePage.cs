using Microsoft.Playwright;
using Uicheck.Core.Tests.Browser;

namespace Uicheck.Core.Tests.Sites;

// The page of a probe of the login, or of a sign-in, without a browser: its go-to comes or runs out of time, the wait
// for the element of the probe ends at once, the look at the element answers as the test says, and its close and its
// let-go are counted; a go-to, a wait or a close that never ends, or ends late, is one the test asks for.
internal sealed class ProbePage
{
    private int _closes;
    private int _disposes;
    private int _goTos;
    private int _looks;
    private int _waits;

    private ProbePage(FakePage page) => Fake = page;

    // The fake page.
    public FakePage Fake { get; }

    // The page, as the core sees it.
    public IPage Page => Fake.Page;

    // The calls of CloseAsync.
    public int Closes => Volatile.Read(ref _closes);

    // The calls of DisposeAsync: the let-go of a page whose making nobody waits for any more.
    public int Disposes => Volatile.Read(ref _disposes);

    // The looks at the element of the probe (IsVisibleAsync).
    public int Looks => Volatile.Read(ref _looks);

    // The calls of GotoAsync.
    public int GoTos => Volatile.Read(ref _goTos);

    // The waits for the element of the probe (WaitForAsync).
    public int Waits => Volatile.Read(ref _waits);

    // Done at the first let-go (DisposeAsync).
    public TaskCompletionSource LetGo { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // A page whose go-to comes (timedOut: fails with the timeout of the browser; goTo: answers with the task it gives, a
    // Task of IResponse), whose element of the probe is there (waitFor: the wait answers with the task it gives), and
    // whose close ends at once (closeNeverEnds: never ends; close: answers with the task it gives, and the page stays
    // open). Each look at the element answers with the task of the next function of looks, the last one past the end;
    // with none, the element shows.
    public static ProbePage Make(
        bool timedOut = false,
        bool closeNeverEnds = false,
        Func<object>? goTo = null,
        Func<object>? waitFor = null,
        Func<object>? close = null,
        params Func<object>[] looks)
    {
        FakePage fake = FakePage.Make();
        ProbePage page = new(fake);
        (ILocator locator, FakeBag bag) = FakeBag.Make<ILocator>();
        _ = bag.Set("First", locator)
            .On("WaitForAsync", () =>
            {
                _ = Interlocked.Increment(ref page._waits);
                return waitFor?.Invoke() ?? Task.CompletedTask;
            })
            .On("IsVisibleAsync", () =>
            {
                int look = Interlocked.Increment(ref page._looks);
                return looks.Length is 0 ? Shown() : looks[Math.Min(look, looks.Length) - 1]();
            });
        _ = fake.On("Locator", () => locator)
            .On("GotoAsync", () =>
            {
                _ = Interlocked.Increment(ref page._goTos);
                if (goTo is not null)
                {
                    return goTo();
                }

                return timedOut
                    ? Task.FromException<IResponse?>(new TimeoutException("Timeout 1000ms exceeded."))
                    : Task.FromResult<IResponse?>(null);
            })
            .On("CloseAsync", () =>
            {
                _ = Interlocked.Increment(ref page._closes);
                if (close is not null)
                {
                    return close();
                }

                if (closeNeverEnds)
                {
                    return Never();
                }

                fake.Close();
                return Task.CompletedTask;
            })
            .On("DisposeAsync", () =>
            {
                _ = Interlocked.Increment(ref page._disposes);
                _ = page.LetGo.TrySetResult();
                return ValueTask.CompletedTask;
            });
        return page;
    }

    // The task of a look that shows the element of the probe.
    public static object Shown() => Task.FromResult(true);

    // The task of a look that never answers.
    public static object Unanswered() => new TaskCompletionSource<bool>().Task.WaitAsync(CancellationToken.None);

    // The task of a call that never ends.
    public static object Never() => new TaskCompletionSource().Task.WaitAsync(CancellationToken.None);

    // The task of a go-to that never answers.
    public static object GoNever() => HeldCall.Of<IResponse?>().Task;

    // A go-to the test holds: it ends, or fails, only when the test says so.
    public static HeldCall HeldGoTo() => HeldCall.Of<IResponse?>();

    // A failure of the browser (a PlaywrightException) with the message given, made by reflection: the types of the
    // browser are named in this tier only as the fakes implement them.
    public static Exception Failure(string message)
    {
        Type failure = Type.GetType("Microsoft.Playwright.PlaywrightException, Microsoft.Playwright", throwOnError: true)!;
        return (Exception)Activator.CreateInstance(failure, message)!;
    }
}
