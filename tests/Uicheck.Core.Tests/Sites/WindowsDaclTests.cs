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
    private const string Administrators = "S-1-5-32-544";
    private const string Users = "S-1-5-32-545";
    private const string AuthenticatedUsers = "S-1-5-11";
    private const string CreatorOwner = "S-1-3-0";

    private const int WriteData = 0x2;
    private const int DeleteChild = 0x40;
    private const int WriteAttributes = 0x100;
    private const int Delete = 0x10000;
    private const int WriteDac = 0x40000;
    private const int WriteOwner = 0x80000;
    private const int Synchronize = 0x100000;
    private const int GenericAll = 0x10000000;
    private const int FullControl = 0x1F01FF;

    // FileSystemRights.Modify (read, write, run and delete, no delete child), with Synchronize as icacls shows it on
    // the root of a stock system drive, and ReadAndExecute with Synchronize.
    private const int Modify = 0x301BF;
    private const int ModifySynchronize = 0x1301BF;
    private const int ReadAndExecute = 0x1200A9;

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

    // The root of a local volume (RootAncestor): the rule of an ancestor without the right to delete it, which a root
    // cannot be (deleted or renamed). Every other right that replaces the park still refuses it.
    [Theory]
    [InlineData(Delete, null)]
    [InlineData(Delete | Synchronize, null)]
    [InlineData(Modify, null)]
    [InlineData(DeleteChild, GrantsOthers)]
    [InlineData(WriteDac, GrantsOthers)]
    [InlineData(WriteOwner, GrantsOthers)]
    [InlineData(GenericAll, GrantsOthers)]
    [InlineData(FullControl, GrantsOthers)]
    [InlineData(Delete | DeleteChild, GrantsOthers)]
    public void Decide_OnTheRootOfAVolume_TheRightToDeleteItIsNoGrant(int everyoneRight, string? expected)
    {
        Assert.Equal(expected, Decide("RootAncestor", [Allow(Everyone, everyoneRight)], User, TrustedInstaller));
        Assert.Equal(expected, Decide("RootAncestor", [Allow(Everyone, everyoneRight, inherited: true)], User, TrustedInstaller));
    }

    // The same rights on any other ancestor: the right to delete it refuses the park there.
    [Theory]
    [InlineData(Delete)]
    [InlineData(Modify)]
    public void Decide_OnAnAncestorThatIsNoRoot_TheRightToDeleteItIsAGrant(int everyoneRight) =>
        Assert.Equal(GrantsOthers, Decide("Ancestor", [Allow(Everyone, everyoneRight)], User, TrustedInstaller));

    // The root of a local volume keeps the rest of the rule of an ancestor: a foreign owner, an entry for another
    // account that replaces the park, and an inherit-only entry that does not apply to the root itself.
    [Fact]
    public void Decide_OnTheRootOfAVolume_TheRestOfTheRuleOfAnAncestorHolds()
    {
        Assert.Equal(ForeignOwner, Decide("RootAncestor", [], User, OtherUser));
        Assert.Equal(GrantsOthers, Decide("RootAncestor", [Allow(OtherUser, DeleteChild)], User, User));
        Assert.Null(Decide("RootAncestor", [Allow(Everyone, FullControl, inheritOnly: true)], User, TrustedInstaller));
        Assert.Null(Decide("RootAncestor", [Allow(User, FullControl)], User, User));
    }

    // The DACL of the root of the system drive of a stock Windows 11 (C:\, as read on the VM of the Windows run):
    // TrustedInstaller owns it; Administrators and LocalSystem have full control, Users read and run, CREATOR OWNER
    // full control on what is made below (inherit-only), and Authenticated Users Modify and Synchronize on the root
    // itself. It passes as the root of a volume; as any other ancestor the right to delete it refuses it.
    [Fact]
    public void Decide_TheRootOfAStockSystemDrive_PassesAsTheRootOfAVolumeOnly()
    {
        Entry[] entries =
        [
            Allow(Administrators, FullControl),
            Allow(LocalSystem, FullControl),
            Allow(Users, ReadAndExecute),
            Allow(AuthenticatedUsers, ModifySynchronize),
            Allow(CreatorOwner, GenericAll, inheritOnly: true),
        ];

        Assert.Null(Decide("RootAncestor", entries, User, TrustedInstaller));
        Assert.Equal(GrantsOthers, Decide("Ancestor", entries, User, TrustedInstaller));
    }

    [Fact]
    public void Decide_NullEntries_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(
            () => WindowsDacl.Decide(entries: null!, User, User, WindowsDacl.Scope.Park));
    }

    private static Entry Allow(string sid, int rights, bool inherited = false, bool inheritOnly = false) =>
        (sid, rights, inherited, inheritOnly, true);

    private static string? Decide(string scope, Entry[] entries, string? userSid, string? ownerSid) =>
        WindowsDacl.Decide(entries, userSid, ownerSid, Enum.Parse<WindowsDacl.Scope>(scope))?.ToString();
}
