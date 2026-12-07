using System.Reflection;

namespace Uicheck.Core.Tests.Browser;

// The making of a page by a fake context: the task NewPageAsync gives, which the test completes with a fake page when
// the making ends. The task is a Task of IPage, made and completed by reflection: the types of the browser are named
// in this tier only as the fakes implement them.
internal sealed class FakeMaking
{
    private static readonly Type _page = Type.GetType("Microsoft.Playwright.IPage, Microsoft.Playwright", throwOnError: true)!;

    private readonly object _source;
    private int _asks;

    public FakeMaking()
    {
        Type source = typeof(TaskCompletionSource<>).MakeGenericType(_page);
        _source = Activator.CreateInstance(source, TaskCreationOptions.RunContinuationsAsynchronously)!;
        Task = _source.GetType().GetProperty("Task", BindingFlags.Public | BindingFlags.Instance)!.GetValue(_source)!;
    }

    // The task of the making, as NewPageAsync gives it.
    public object Task { get; }

    // What the test does when the core asks for the making, before the fake context gives its task (null: nothing).
    public Action? Asked { get; set; }

    // How many times the core asked for the making.
    public int Asks => Volatile.Read(ref _asks);

    // The core asks for the making: counted, the test's hook runs, and the task of the making is given.
    public object Ask()
    {
        _ = Interlocked.Increment(ref _asks);
        Asked?.Invoke();
        return Task;
    }

    // The making ends with the page.
    public void Complete(FakePage page) =>
        _ = _source.GetType().GetMethod("TrySetResult", BindingFlags.Public | BindingFlags.Instance)!.Invoke(_source, [page.Page]);

    // A Task of IPage done already with the page (null: with none), as a member of the browser that answers at once.
    public static object Done(FakePage? page)
    {
        MethodInfo done = typeof(Task).GetMethod(nameof(System.Threading.Tasks.Task.FromResult), BindingFlags.Public | BindingFlags.Static)!;
        return done.MakeGenericMethod(_page).Invoke(obj: null, [page?.Page])!;
    }
}
