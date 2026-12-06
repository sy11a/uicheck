using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Uicheck.Parked.Tests;

// The set-up and the tear-down of the NUnit bases of a page test, called in the order NUnit calls them:
// the set-up methods from the base to the type, the tear-down methods from the type to the base. The
// xunit test is the runner: NUnit's own engine is not part of the lock file.
internal static class NUnitLifecycle
{
    private const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        | BindingFlags.DeclaredOnly;

    public static async Task SetUpAsync(object test)
    {
        foreach (MethodInfo method in Methods(test.GetType(), typeof(NUnit.Framework.SetUpAttribute), baseFirst: true))
        {
            await InvokeAsync(method, test);
        }
    }

    public static async Task TearDownAsync(object test)
    {
        foreach (MethodInfo method in Methods(test.GetType(), typeof(NUnit.Framework.TearDownAttribute), baseFirst: false))
        {
            await InvokeAsync(method, test);
        }
    }

    // The set-up of the driver alone, as Playwright.NUnit makes it before it asks for the options of the launch: the
    // set-up methods of the worker and of the driver (the bases of PlaywrightTest), no browser, no context.
    public static async Task DriverSetUpAsync(object test)
    {
        foreach (MethodInfo method in Methods(test.GetType(), typeof(NUnit.Framework.SetUpAttribute), baseFirst: true)
            .Where(m => OfTheDriver(m)))
        {
            await InvokeAsync(method, test);
        }
    }

    // The tear-down of what DriverSetUpAsync made.
    public static async Task DriverTearDownAsync(object test)
    {
        foreach (MethodInfo method in Methods(test.GetType(), typeof(NUnit.Framework.TearDownAttribute), baseFirst: false)
            .Where(m => OfTheDriver(m)))
        {
            await InvokeAsync(method, test);
        }
    }

    // The set-up methods of the type, for the test that the lifecycle is found at all.
    public static string[] SetUpNames(Type type) =>
        [.. Methods(type, typeof(NUnit.Framework.SetUpAttribute), baseFirst: true).Select(m => m.DeclaringType!.Name + "." + m.Name)];

    // The bases of a page test that make and keep its driver: the worker and the driver itself.
    private static readonly string[] _driverTypes = ["WorkerAwareTest", "PlaywrightTest"];

    // A method of the worker or of the driver of Playwright.NUnit.
    private static bool OfTheDriver(MethodInfo method) =>
        method.DeclaringType!.Namespace is "Microsoft.Playwright.NUnit" && _driverTypes.Contains(method.DeclaringType.Name, StringComparer.Ordinal);

    private static List<MethodInfo> Methods(Type type, Type attribute, bool baseFirst)
    {
        List<MethodInfo> found = [];
        for (Type? current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            found.AddRange(current.GetMethods(Own).Where(m => m.IsDefined(attribute, inherit: false)));
        }

        if (baseFirst)
        {
            found.Reverse();
        }

        return found;
    }

    private static async Task InvokeAsync(MethodInfo method, object test)
    {
        try
        {
            if (method.Invoke(test, parameters: null) is Task task)
            {
                await task;
            }
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
        }
    }
}
