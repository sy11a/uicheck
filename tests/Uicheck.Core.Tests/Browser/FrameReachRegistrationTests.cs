using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The registration of the engine of the check of a frame with a driver, without a browser: the selectors of a fake
// driver note each registration. The engine is registered under its name as a content script, so the driver runs it in
// the isolated world of each frame, where no script of a page runs; its script reads the origin of the frame's own window
// and of the top window. A driver gets it once: later callers, at once or meanwhile, get the same registration; a
// registration that failed or was canceled is made again by the next caller.
public sealed class FrameReachRegistrationTests
{
    // A fake driver whose selectors answer each registration: the first with the failure given (a canceled one for an
    // OperationCanceledException), when there is one; any other with the pending registration given, or done at once
    // without one. The registrations so far: the name and the options of each.
    private static (IPlaywright Driver, List<(string Name, object? Options)> Made) Driver(
        TaskCompletionSource? pending = null,
        Exception? firstFails = null)
    {
        List<(string Name, object? Options)> made = [];
        (ISelectors selectors, FakeBag selectorsBag) = FakeBag.Make<ISelectors>();
        _ = selectorsBag.OnCall("RegisterAsync", args =>
        {
            int count;
            lock (made)
            {
                made.Add(((string)args[0]!, args[1]));
                count = made.Count;
            }

            object answer = (count, firstFails) switch
            {
                (1, OperationCanceledException) => Task.FromCanceled(new CancellationToken(canceled: true)),
                (1, { } failure) => Task.FromException(failure),
                _ => pending?.Task ?? Task.CompletedTask,
            };
            return answer;
        });
        (IPlaywright driver, FakeBag driverBag) = FakeBag.Make<IPlaywright>();
        _ = driverBag.Set("Selectors", selectors);
        return (driver, made);
    }

    // A property of the options of a registration, read by its name.
    private static object? Option(object? options, string name) => options?.GetType().GetProperty(name)?.GetValue(options);

    // The engine is registered under its name, as a content script (the isolated world of the frame), with the script
    // that compares the origin of the frame's window with that of the top window.
    [Fact]
    public async Task Register_TheEngine_IsAContentScriptUnderItsNameAsync()
    {
        (IPlaywright driver, List<(string Name, object? Options)> made) = Driver();

        await FrameReach.RegisterAsync(driver);

        (string name, object? options) = Assert.Single(made);
        Assert.Equal("uicheck-reach", name);
        Assert.Equal(FrameReach.Engine, name);
        Assert.Equal(true, Option(options, "ContentScript"));
        string script = Assert.IsType<string>(Option(options, "Script"));
        Assert.Contains("self.origin", script, StringComparison.Ordinal);
        Assert.Contains("top.origin", script, StringComparison.Ordinal);
        Assert.Equal(FrameReach.Engine + "=yes", FrameReach.Reached);
        Assert.Equal(FrameReach.Engine + "=no", FrameReach.NotReached);
    }

    // A second caller once the registration is made, and one while it is under way, get the same registration: the
    // driver is asked once.
    [Fact]
    public async Task Register_Twice_AsksTheDriverOnceAsync()
    {
        TaskCompletionSource pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (IPlaywright driver, List<(string Name, object? Options)> made) = Driver(pending);

        Task first = FrameReach.RegisterAsync(driver);
        Task meanwhile = FrameReach.RegisterAsync(driver);
        pending.SetResult();
        await first;
        Task after = FrameReach.RegisterAsync(driver);
        await after;

        Assert.Same(first, meanwhile);
        Assert.Same(first, after);
        _ = Assert.Single(made);
    }

    // Callers on many threads at once register the engine once.
    [Fact]
    public async Task Register_ByManyCallersAtOnce_AsksTheDriverOnceAsync()
    {
        TaskCompletionSource pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (IPlaywright driver, List<(string Name, object? Options)> made) = Driver(pending);
        Task[] registrations = new Task[16];

        _ = Parallel.For(0, registrations.Length, index => registrations[index] = FrameReach.RegisterAsync(driver));
        pending.SetResult();
        await Task.WhenAll(registrations);

        _ = Assert.Single(made);
        Assert.All(registrations, registration => Assert.Same(registrations[0], registration));
    }

    // A registration the driver failed, or canceled, is made again by the next caller; once one is made, it stays.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Register_AfterAFailedRegistration_IsMadeAgainAsync(bool canceled)
    {
        Exception failure = canceled ? new OperationCanceledException() : new InvalidOperationException("the driver refused the engine");
        (IPlaywright driver, List<(string Name, object? Options)> made) = Driver(firstFails: failure);

        Task failed = FrameReach.RegisterAsync(driver);
        Assert.True(canceled ? failed.IsCanceled : failed.IsFaulted, failed.Status.ToString());
        Task again = FrameReach.RegisterAsync(driver);
        await again;
        Task kept = FrameReach.RegisterAsync(driver);

        Assert.NotSame(failed, again);
        Assert.Same(again, kept);
        Assert.Equal(2, made.Count);
    }

    // Two drivers each get the engine.
    [Fact]
    public async Task Register_TwoDrivers_RegistersWithEachAsync()
    {
        (IPlaywright one, List<(string Name, object? Options)> madeOne) = Driver();
        (IPlaywright other, List<(string Name, object? Options)> madeOther) = Driver();

        await FrameReach.RegisterAsync(one);
        await FrameReach.RegisterAsync(other);

        _ = Assert.Single(madeOne);
        _ = Assert.Single(madeOther);
    }
}
