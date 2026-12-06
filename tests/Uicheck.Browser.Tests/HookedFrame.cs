using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Playwright;
using Uicheck.Core.Browser;

namespace Uicheck.Browser.Tests;

// A frame of the browser that a test made the current frame of a tab: every member goes to the real frame, and the
// checks of the frame (the selectors of the engine of the check) can run a step of the test before or after the count
// of a given ask. An ask is named by its word: "yes", "no", "mark" (the first check of a seal) or "held" (a later check
// of a seal), and counted from 1 per word. The words of the asks are kept in order. A proxy made at run time derives
// from this class, so it is not sealed.
internal class HookedFrame : DispatchProxy
{
    private const string Head = FrameReach.Engine + "=";

    private readonly Lock _gate = new();
    private readonly List<string> _words = [];
    private readonly List<Step> _steps = [];
    // The real frame.
    public IFrame Inner { get; private set; } = null!;

    // The words of the asks so far, in order.
    public IReadOnlyList<string> Words
    {
        get
        {
            lock (_gate)
            {
                return [.. _words];
            }
        }
    }

    // The steps that ran so far.
    public int Ran
    {
        get
        {
            lock (_gate)
            {
                return _steps.Count(step => step.Done);
            }
        }
    }

    // The proxy of a real frame, and the hooks of it.
    public static (IFrame Frame, HookedFrame Hooks) Wrap(IFrame inner)
    {
        IFrame proxy = Create<IFrame, HookedFrame>();
        HookedFrame hooks = (HookedFrame)(object)proxy;
        hooks.Inner = inner;
        return (proxy, hooks);
    }

    // Runs the step once, before the count of the ask of the word and the number given.
    public void Before(string word, int number, Func<Task> step) => Add(new Step(word, number, after: false, step));

    // Runs the step once, after the count of the ask of the word and the number given, before the count reaches the tool.
    public void After(string word, int number, Func<Task> step) => Add(new Step(word, number, after: true, step));

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            throw new InvalidOperationException("the proxy got no method");
        }

        object? result = Forward(targetMethod, Inner, args);
        if (targetMethod.Name is "Locator" && args is [string selector, ..] && selector.StartsWith(Head, StringComparison.Ordinal)
            && result is ILocator locator)
        {
            return HookedLocator.Wrap(locator, this, Word(selector[Head.Length..]));
        }

        return result;
    }

    // The count of an ask of the check, with the steps of the test around it.
    internal async Task<int> CountAsync(string word, Func<Task<int>> count)
    {
        int number;
        lock (_gate)
        {
            _words.Add(word);
            number = _words.Count(said => string.Equals(said, word, StringComparison.Ordinal));
        }

        _ = await RunAsync(word, number, after: false);
        int counted = await count();
        _ = await RunAsync(word, number, after: true);
        return counted;
    }

    // A call of a member of the real object; a failure is the failure of the member itself.
    internal static object? Forward(MethodInfo method, object? target, object?[]? args)
    {
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }

    // The word of an ask from the word of its selector.
    private static string Word(string said)
    {
        if (said.StartsWith("mark-", StringComparison.Ordinal))
        {
            return "mark";
        }

        return said.StartsWith("held-", StringComparison.Ordinal) ? "held" : said;
    }

    private void Add(Step step)
    {
        lock (_gate)
        {
            _steps.Add(step);
        }
    }

    // Runs the step due at an ask, if any; true when one ran.
    private async Task<bool> RunAsync(string word, int number, bool after)
    {
        Step? due;
        lock (_gate)
        {
            due = _steps.Find(step => !step.Done && step.After == after && step.Number == number
                && string.Equals(step.Word, word, StringComparison.Ordinal));
            due?.Done = true;
        }

        if (due is null)
        {
            return false;
        }

        await due.Run();
        return true;
    }

    // A step of the test at an ask.
    private sealed class Step(string word, int number, bool after, Func<Task> run)
    {
        public string Word { get; } = word;

        public int Number { get; } = number;

        public bool After { get; } = after;

        public Func<Task> Run { get; } = run;

        public bool Done { get; set; }
    }
}
