namespace Uicheck.Core.Tests.Output;

// A temp directory per test, deleted on dispose.
internal sealed class TempDirectory : IDisposable
{
    // The directory path; it is not created until a test needs it.
    public string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "uicheck-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (!Directory.Exists(Path))
        {
            return;
        }

        Directory.Delete(Path, recursive: true);
    }
}
