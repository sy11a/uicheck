using Uicheck.Core.Sites;
using Xunit;
using Entry = (string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow);

namespace Uicheck.Core.Tests.Sites;

// The neutral answer of the rule of the owner and the DACL on Windows (#74), on plain values: a foreign owner, a grant
// to another account, or nothing. The full table of the rights is in the tests of the line of the park
// (WindowsDaclRefusalTests); here a few rows per scope, where the neutral answer tells what the line does not (on an
// ancestor both answers are one line). The readers of the raw ACL, the file handle and the owner run only on Windows.
public sealed class WindowsDaclTests
{
    private const string User = "S-1-5-21-1000000000-2000000000-3000000000-1001";
    private const string OtherUser = "S-1-5-21-1000000000-2000000000-3000000000-1002";
    private const string Everyone = "S-1-1-0";
    private const string LocalSystem = "S-1-5-18";
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    private const int WriteData = 0x2;
    private const int WriteAttributes = 0x100;
    private const int Delete = 0x10000;
    private const int FullControl = 0x1F01FF;

    private const string ForeignOwner = nameof(WindowsDacl.Refusal.ForeignOwner);
    private const string GrantsOthers = nameof(WindowsDacl.Refusal.GrantsOthers);

    [Theory]
    [InlineData("Park", OtherUser, null)]
    [InlineData("Parked", OtherUser, null)]
    [InlineData("File", OtherUser, null)]
    [InlineData("Ancestor", OtherUser, null)]
    [InlineData("Park", User, WriteData)]
    [InlineData("Parked", User, WriteAttributes)]
    [InlineData("File", User, WriteAttributes)]
    [InlineData("Ancestor", User, Delete)]
    [InlineData("Park", TrustedInstaller, null)]
    public void Decide_AnOwnerOrAGrant_GivesTheNeutralAnswer(string scope, string owner, int? everyoneRight)
    {
        Entry[] entries = everyoneRight is int right ? [Allow(Everyone, right)] : [];
        string expected = owner == User ? GrantsOthers : ForeignOwner;

        Assert.Equal(expected, Decide(scope, entries, User, owner));
    }

    [Theory]
    [InlineData("Park")]
    [InlineData("Parked")]
    [InlineData("File")]
    [InlineData("Ancestor")]
    public void Decide_TheUserOwnsAndOnlyTrustedAccountsAreGranted_Passes(string scope)
    {
        Entry[] entries = [Allow(User, FullControl), Allow(LocalSystem, FullControl, inherited: true)];

        Assert.Null(Decide(scope, entries, User, User));
    }

    [Fact]
    public void Decide_OnAnAncestor_TrustedInstallerOwnsAndWritingTheAttributesIsNoGrant()
    {
        Assert.Null(Decide("Ancestor", [], User, TrustedInstaller));
        Assert.Null(Decide("Ancestor", [Allow(Everyone, WriteAttributes)], User, User));
        Assert.Equal(GrantsOthers, Decide("Ancestor", [Allow(Everyone, Delete)], User, TrustedInstaller));
    }

    [Fact]
    public void Decide_AForeignOwnerAndAGrant_GivesTheOwner()
    {
        Assert.Equal(ForeignOwner, Decide("Park", [Allow(Everyone, FullControl)], User, OtherUser));
        Assert.Equal(ForeignOwner, Decide("Ancestor", [Allow(Everyone, FullControl)], User, OtherUser));
    }

    [Theory]
    [InlineData("Park")]
    [InlineData("File")]
    [InlineData("Ancestor")]
    public void Decide_NoUserOrNoOwner_IsAForeignOwner(string scope)
    {
        Assert.Equal(ForeignOwner, Decide(scope, [], userSid: null, ownerSid: User));
        Assert.Equal(ForeignOwner, Decide(scope, [], userSid: User, ownerSid: string.Empty));
    }

    [Fact]
    public void Decide_NullEntries_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(
            () => WindowsDacl.Decide(entries: null!, User, User, WindowsDacl.Scope.Park));
    }

    private static Entry Allow(string sid, int rights, bool inherited = false) =>
        (sid, rights, inherited, false, true);

    private static string? Decide(string scope, Entry[] entries, string? userSid, string? ownerSid) =>
        WindowsDacl.Decide(entries, userSid, ownerSid, Enum.Parse<WindowsDacl.Scope>(scope))?.ToString();
}
