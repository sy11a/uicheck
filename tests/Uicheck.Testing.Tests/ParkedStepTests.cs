using Xunit;

namespace Uicheck.Testing.Tests;

// The map of a failed step to its line (#45, the seam ParkedTest.StepAsync): a step that throws fails the test with
// the line the host gives for it, never with the text of the exception. By name: this small-tier project must not
// name a Playwright or an NUnit symbol (R-025). One failure per test: the NUnit context outside NUnit gathers a
// second one into a "multiple failures" message.
public sealed class ParkedStepTests
{
    private const string Failure = "NUnit.Framework.AssertionException";

    // The text of every exception of these tests: no line may hold it.
    private const string Secret = "s3cr3t-step-text";

    // An exception of Playwright, made by name.
    private static Exception PlaywrightException()
    {
        Type type = Type.GetType("Microsoft.Playwright.PlaywrightException, Microsoft.Playwright", throwOnError: true)!;
        return (Exception)Activator.CreateInstance(type, Secret)!;
    }

    private static Exception Thrown(string kind)
    {
        return kind switch
        {
            "invalid-operation" => new InvalidOperationException(Secret),
            "format" => new FormatException(Secret),
            "io" => new IOException(Secret),
            "playwright" => PlaywrightException(),
            "timeout" => new TimeoutException(Secret),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    // A step that throws: the failure of NUnit with the line alone.
    private static async Task<Exception> FailureOfAsync(string command, Exception thrown)
    {
        Exception failure = await Assert.ThrowsAnyAsync<Exception>(
            async () => await ParkedTest.StepAsync<int>(command, () => throw thrown));
        Assert.Equal(Failure, failure.GetType().FullName);
        Assert.DoesNotContain(Secret, failure.Message, StringComparison.Ordinal);
        return failure;
    }

    [Fact]
    public async Task StepAsync_AStepThatThrowsAPlainException_IsCommandFailedAsync()
    {
        Exception failure = await FailureOfAsync("get", new InvalidOperationException("x"));

        Assert.Equal("command failed: get", failure.Message);
    }

    // Any exception that is no stop and no result of NUnit is the failure of the command; a timeout is the timeout of
    // the command. A Playwright exception keeps the answer it had before the seam.
    [Theory]
    [InlineData("invalid-operation", "net", "command failed: net")]
    [InlineData("format", "act", "command failed: act")]
    [InlineData("io", "get", "command failed: get")]
    [InlineData("playwright", "get", "command failed: get")]
    [InlineData("playwright", "open", "command failed: open")]
    [InlineData("timeout", "get", "timeout: get")]
    [InlineData("timeout", "act", "timeout: act")]
    public async Task StepAsync_AStepThatThrows_IsTheLineOfTheCommandAndNotTheTextAsync(string kind, string command, string line)
    {
        Exception failure = await FailureOfAsync(command, Thrown(kind));

        Assert.Equal(line, failure.Message);
    }

    // The Playwright exception of the test is the one of Playwright, not one of the same name.
    [Fact]
    public void PlaywrightException_OfTheTests_IsThePlaywrightExceptionOfThePackage()
    {
        Exception exception = PlaywrightException();

        Assert.Equal("Microsoft.Playwright", exception.GetType().Assembly.GetName().Name);
        Assert.Equal(Secret, exception.Message);
    }

    // The stop of the test passes as it is.
    [Fact]
    public async Task StepAsync_AStepThatIsCancelled_PassesTheCancelAsItIsAsync()
    {
        OperationCanceledException thrown = new(Secret);

        OperationCanceledException passed = await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await ParkedTest.StepAsync<int>("get", () => throw thrown));

        Assert.Same(thrown, passed);
    }

    // A step that does not throw gives its value.
    [Fact]
    public async Task StepAsync_AStepThatAnswers_GivesItsValueAsync()
    {
        int value = await ParkedTest.StepAsync("get", () => Task.FromResult(42));

        Assert.Equal(42, value);
    }
}
