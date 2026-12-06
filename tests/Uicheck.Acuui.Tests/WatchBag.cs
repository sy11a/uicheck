using System.Reflection;

namespace Uicheck.Acuui.Tests;

// An object of the browser (a frame, a request, a handle) whose properties and methods a test sets by name; any other
// member fails the test.
// A proxy made at run time derives from this class, so it is not sealed.
internal class WatchBag : DispatchProxy
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, object?> _properties = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, Func<object?>> _methods = [with(StringComparer.Ordinal)];

    // The proxy itself, as its interface sees it.
    public object Self { get; private set; } = null!;

    // A fake of the interface T.
    public static (T Proxy, WatchBag Bag) Make<T>()
        where T : class
    {
        T proxy = Create<T, WatchBag>();
        WatchBag bag = (WatchBag)(object)proxy;
        bag.Self = proxy;
        return (proxy, bag);
    }

    // Sets a property to a value.
    public WatchBag Set(string name, object? value)
    {
        lock (_gate)
        {
            _properties["get_" + name] = value;
        }

        return this;
    }

    // Sets a method, every overload of its name, to what a function gives on each call; the arguments are not read.
    public WatchBag On(string method, Func<object?> answer)
    {
        lock (_gate)
        {
            _methods[method] = answer;
        }

        return this;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        Func<object?>? method;
        lock (_gate)
        {
            if (_properties.TryGetValue(targetMethod.Name, out object? value))
            {
                return value;
            }

            method = _methods.GetValueOrDefault(targetMethod.Name);
        }

        return method is not null ? method() : throw new NotSupportedException("the fake has no " + targetMethod.Name);
    }
}
