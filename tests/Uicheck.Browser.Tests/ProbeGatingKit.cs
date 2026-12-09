using Uicheck.Core.Host;
using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Browser.Tests;

// The helpers of the tests of the gating of the probe of the login, shared by ProbeGatingTests and
// ProbeGatingRenewedTests: the loss of the login the session forgets with the site, and the file of the state with one
// line end more, which the cache clear of a live context carries over.
internal static class ProbeGatingKit
{
    // The site forgets its sign-ins, and the session forgets its last probe, so its next command probes again.
    internal static async Task LoseTheLoginAsync(LabHost lab, string session)
    {
        lab.Fixture.InvalidateLoginSessions();
        lab.Probe = (live, _) =>
        {
            live.NoteProbe(DateTimeOffset.MinValue);
            return Task.FromResult(new Answer("probe forgotten", ExitCode.Ok));
        };
        HostReply forgotten = await lab.AskAsync(session, "__probe");
        Assert.Equal("probe forgotten", forgotten.Line);
    }

    internal static async Task AddALineEndToTheStateFileAsync(LabHost lab)
    {
        string saved = await File.ReadAllTextAsync(lab.Paths.StorageStatePath, TestContext.Current.CancellationToken);
        Assert.True(StorageState.Save(lab.Paths, saved + "\n"));
    }
}
