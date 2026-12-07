using System.Reflection;
using Uicheck.Core.Host;

namespace Uicheck.Core.Tests.Browser;

// A browser of the host without a browser: alive from the start, at the generation the test keeps (a generation the
// session's context does not meet makes its next command restart the page), the browser it ensures is there, and a
// context of its own maker for every open (the test gives the maker, so a session, a probe and a restart each get
// their own). Any other member fails the test. A proxy made at run time derives from this class, so it is not sealed;
// the types of the browser are named in this tier only as the fakes implement them.
internal class FakeHostBrowser : DispatchProxy
{
    private static readonly Type _context = Type.GetType("Microsoft.Playwright.IBrowserContext, Microsoft.Playwright", throwOnError: true)!;

    private Func<object> _make = null!;

    public int Generation { get; set; }

    public bool IsAlive { get; set; } = true;

    // A browser of the host whose contexts come from the maker: each call makes one, as an object the core sees as a
    // context of the browser.
    public static IHostBrowser Make(Func<object> make)
    {
        IHostBrowser proxy = Create<IHostBrowser, FakeHostBrowser>();
        FakeHostBrowser fake = (FakeHostBrowser)(object)proxy;
        fake._make = make;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        return targetMethod.Name switch
        {
            "get_Generation" => Generation,
            "get_IsAlive" => IsAlive,
            "EnsureAsync" => Task.FromResult(true),
            "RestartAsync" => RestartAsync(),
            "NewContextAsync" => Done(_make()),
            "Dispose" => null,
            _ => throw new NotSupportedException("the fake browser of the host has no " + targetMethod.Name),
        };
    }

    // The browser goes away and comes back at a new generation, as a crash leaves it.
    private Task<bool> RestartAsync()
    {
        Generation++;
        IsAlive = true;
        return Task.FromResult(true);
    }

    // A task of a context done already with the context, as a member of the browser answers at once.
    private static object Done(object context)
    {
        MethodInfo done = typeof(Task).GetMethod(nameof(System.Threading.Tasks.Task.FromResult), BindingFlags.Public | BindingFlags.Static)!;
        return done.MakeGenericMethod(_context).Invoke(obj: null, [context])!;
    }
}
