using Uicheck.Core.Output;
using Uicheck.Core.Sites;
using Xunit;

namespace Uicheck.Core.Tests.Sites;

// The answer of a lost login whose saved state was renewed while the session was up: only a lost login whose file of
// the state is there to use and holds other text than the session recorded at its last open from the file answers the
// renewed login.
public sealed class RenewedLoginTests
{
    private const string Held = "{\"cookies\":[\"old\"]}";

    private const string Other = "{\"cookies\":[\"new\"]}";

    private static readonly Answer _expired = new("login expired: run uicheck login lab", ExitCode.Unavailable);

    [Theory]
    [InlineData(Other)]
    [InlineData("{\"Cookies\":[\"old\"]}")]
    [InlineData(Held + "\n")]
    public void RenewedOrProbe_LostLoginAndOtherText_AnswersLoginRenewed(string file)
    {
        Answer answer = LoginProbe.RenewedOrProbe(_expired, StorageStateUse.Ready(file), Held);

        Assert.Equal(new Answer("login renewed: rerun after uicheck stop", ExitCode.Unavailable), answer);
    }

    [Fact]
    public void RenewedOrProbe_LostLoginAndTheSameText_KeepsTheLostLogin()
    {
        Answer answer = LoginProbe.RenewedOrProbe(_expired, StorageStateUse.Ready(Held), Held);

        Assert.Same(_expired, answer);
    }

    [Fact]
    public void RenewedOrProbe_LostLoginAndNoFile_KeepsTheLostLogin()
    {
        Answer answer = LoginProbe.RenewedOrProbe(_expired, StorageStateUse.None, Held);

        Assert.Same(_expired, answer);
    }

    [Fact]
    public void RenewedOrProbe_LostLoginAndARefusedFile_KeepsTheLostLogin()
    {
        Answer answer = LoginProbe.RenewedOrProbe(_expired, StorageStateUse.Refused("storage-state.json"), Held);

        Assert.Same(_expired, answer);
    }

    [Fact]
    public void RenewedOrProbe_NoRememberedState_KeepsTheLostLogin()
    {
        Answer answer = LoginProbe.RenewedOrProbe(_expired, StorageStateUse.Ready(Other), state: null);

        Assert.Same(_expired, answer);
    }

    [Theory]
    [InlineData("site timeout: http://127.0.0.1:5000/__login/home", 4)]
    [InlineData("site unavailable: http://127.0.0.1:5000/__login/home", 3)]
    public void RenewedOrProbe_NotALostLogin_KeepsTheAnswerWhateverTheFileSays(string line, int code)
    {
        Answer probe = new(line, (ExitCode)code);
        StorageStateUse[] files =
        [
            StorageStateUse.Ready(Other),
            StorageStateUse.Ready(Held),
            StorageStateUse.None,
            StorageStateUse.Refused("storage-state.json"),
        ];

        Assert.All(files, file => Assert.Same(probe, LoginProbe.RenewedOrProbe(probe, file, Held)));
    }
}
