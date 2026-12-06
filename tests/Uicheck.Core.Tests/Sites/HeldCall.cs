namespace Uicheck.Core.Tests.Sites;

// A call of the browser the test holds: its task, as a member of a fake gives it, which ends only when the test ends
// it, if ever. The task is typed by the result the member gives; the test names the types of the browser only as the
// type of the result, so it holds the task as an object.
internal sealed class HeldCall
{
    private readonly Func<object?, bool> _end;
    private readonly Func<Exception, bool> _fail;

    private HeldCall(object task, Func<object?, bool> end, Func<Exception, bool> fail)
    {
        Task = task;
        _end = end;
        _fail = fail;
    }

    // The task of the call: a Task of the result.
    public object Task { get; }

    // A held call whose result is a T.
    public static HeldCall Of<T>()
    {
        TaskCompletionSource<T> source = new(TaskCreationOptions.RunContinuationsAsynchronously);
        object task = source.Task;
        return new HeldCall(task, value => source.TrySetResult((T)value!), failure => source.TrySetException(failure));
    }

    // A function that makes the call, as a seam of the core takes it.
    public Func<Task<T>> Call<T>() => async () => await (Task<T>)Task;

    // The call ends with the value.
    public void End(object? value) => _ = _end(value);

    // The call fails with the failure.
    public void Fail(Exception failure) => _ = _fail(failure);
}
