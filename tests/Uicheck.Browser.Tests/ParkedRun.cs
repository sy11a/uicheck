namespace Uicheck.Browser.Tests;

// One run of a parked test: the variables of the process point at the lab, the NUnit set-up is done
// (browser, context with the login state, page); the dispose is the tear-down and puts the variables back.
internal sealed class ParkedRun : IAsyncDisposable
{
    private readonly ParkedEnv _env;

    private ParkedRun(LabParked test, ParkedEnv env)
    {
        Test = test;
        _env = env;
    }

    public LabParked Test { get; }

    public static async Task<ParkedRun> StartAsync(ParkedWorld world, string site = "lab")
    {
        ParkedEnv env = world.Use();
        LabParked test = new(site);
        try
        {
            await NUnitLifecycle.SetUpAsync(test);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // NUnit tears down what the set-up made, whether or not the set-up failed.
            await NUnitLifecycle.TearDownAsync(test);
            env.Dispose();
            throw;
        }

        return new ParkedRun(test, env);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await NUnitLifecycle.TearDownAsync(Test);
        }
        finally
        {
            _env.Dispose();
        }
    }
}
