using System.Reflection;

namespace Uicheck.Core.Tests.Browser;

// An object of the browser (a frame, a request, a response, an element) whose properties and methods a test sets by
// name; any other member fails the test. A proxy made at run time derives from this class, so it is not sealed.
internal class FakeBag : DispatchProxy
{
    private readonly Dictionary<string, Func<object?[], object?>> _members = [with(StringComparer.Ordinal)];

    // The proxy itself, as its interface sees it.
    public object Self { get; private set; } = null!;

    // A fake of the interface T.
    public static (T Proxy, FakeBag Bag) Make<T>()
        where T : class
    {
        T proxy = Create<T, FakeBag>();
        FakeBag bag = (FakeBag)(object)proxy;
        bag.Self = proxy;
        return (proxy, bag);
    }

    // Sets a property to a value.
    public FakeBag Set(string name, object? value)
    {
        _members["get_" + name] = _ => value;
        return this;
    }

    // Sets a property to what a function gives when it is read (it may throw).
    public FakeBag Get(string name, Func<object?> value)
    {
        _members["get_" + name] = _ => value();
        return this;
    }

    // Sets a method, every overload of its name, to what a function gives on each call (it may throw); the arguments
    // are not read.
    public FakeBag On(string method, Func<object?> answer)
    {
        _members[method] = _ => answer();
        return this;
    }

    // Sets a method, every overload of its name, to what a function gives on each call from the arguments of the call
    // (it may throw).
    public FakeBag OnCall(string method, Func<object?[], object?> answer)
    {
        _members[method] = answer;
        return this;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        return _members.TryGetValue(targetMethod.Name, out Func<object?[], object?>? member)
            ? member(args ?? [])
            : throw new NotSupportedException("the fake has no " + targetMethod.Name);
    }
}
