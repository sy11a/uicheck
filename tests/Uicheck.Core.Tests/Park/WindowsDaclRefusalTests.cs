using Uicheck.Core.Park;
using Uicheck.Core.Sites;
using Xunit;
using Entry = (string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow);

namespace Uicheck.Core.Tests.Park;

// The decision of the rule of a directory of the park on Windows (#74), on plain values: it needs no Windows type, so
// it runs here. The owner must be the user (on an ancestor also LocalSystem, Administrators or TrustedInstaller), and
// no allow entry may grant a right of the scope to an account that is neither the user, nor LocalSystem, nor
// Administrators.
public sealed class WindowsDaclRefusalTests
{
    private const string User = "S-1-5-21-1000000000-2000000000-3000000000-1001";
    private const string OtherUser = "S-1-5-21-1000000000-2000000000-3000000000-1002";
    private const string Everyone = "S-1-1-0";
    private const string AuthenticatedUsers = "S-1-5-11";
    private const string Users = "S-1-5-32-545";
    private const string LocalSystem = "S-1-5-18";
    private const string Administrators = "S-1-5-32-544";
    private const string CreatorOwner = "S-1-3-0";
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    private const string Writable = "is writable by others";
    private const string ParkedWritable = "parked is writable by others";
    private const string Foreign = "is not owned by the user";
    private const string ParkedForeign = "parked is not owned by the user";
    private const string ForeignAncestor = "has an ancestor others can change";

    // The rights, by their numbers (FileSystemRights and the generic bits of an access mask).
    private const int ReadData = 0x1;
    private const int WriteData = 0x2;
    private const int AppendData = 0x4;
    private const int ReadExtendedAttributes = 0x8;
    private const int WriteExtendedAttributes = 0x10;
    private const int Execute = 0x20;
    private const int DeleteChild = 0x40;
    private const int ReadAttributes = 0x80;
    private const int WriteAttributes = 0x100;
    private const int Delete = 0x10000;
    private const int ReadPermissions = 0x20000;
    private const int ChangePermissions = 0x40000;
    private const int TakeOwnership = 0x80000;
    private const int Synchronize = 0x100000;
    private const int GenericAll = 0x10000000;
    private const int GenericExecute = 0x20000000;
    private const int GenericWrite = 0x40000000;
    private const int GenericRead = unchecked((int)0x80000000);

    private const int FullControl = 0x1F01FF;
    private const int Modify = 0x301BF;
    private const int ReadAndExecute = 0x1200A9;

    private static readonly int[] _everyRight =
    [
        ReadData, WriteData, AppendData, ReadExtendedAttributes, WriteExtendedAttributes, Execute, DeleteChild,
        ReadAttributes, WriteAttributes, Delete, ReadPermissions, ChangePermissions, TakeOwnership, Synchronize,
        GenericAll, GenericExecute, GenericWrite, GenericRead,
    ];

    // The rights that refuse, per scope, written out here rather than taken from the source. Writing the attributes
    // or the extended attributes refuses on the park, parked and a file (a reparse point), not on an ancestor.
    private static readonly int[] _parkRefuses =
    [
        WriteData, AppendData, WriteExtendedAttributes, DeleteChild, WriteAttributes, Delete, ChangePermissions,
        TakeOwnership, GenericAll, GenericWrite,
    ];

    private static readonly int[] _ancestorRefuses =
        [DeleteChild, Delete, ChangePermissions, TakeOwnership, GenericAll];

    private static readonly int[] _fileRefuses =
    [
        WriteData, AppendData, WriteExtendedAttributes, WriteAttributes, Delete, ChangePermissions, TakeOwnership,
        GenericAll, GenericWrite,
    ];

    private static readonly string[] _scopes = ["Park", "Parked", "Ancestor", "File"];

    // Explicit, inherited, inherited and inherit-only.
    private static readonly (bool Inherited, bool InheritOnly)[] _entryKinds = [(false, false), (true, false), (true, true)];

    // Every right alone, for another account, on every scope: refused with the reason of the scope, or passes.
    public static TheoryData<string, int, string?> EachRightAlone()
    {
        TheoryData<string, int, string?> data = [];
        foreach (int right in _everyRight)
        {
            data.Add("Park", right, _parkRefuses.Contains(right) ? Writable : null);
            data.Add("Parked", right, _parkRefuses.Contains(right) ? ParkedWritable : null);
            data.Add("Ancestor", right, _ancestorRefuses.Contains(right) ? ForeignAncestor : null);
            data.Add("File", right, _fileRefuses.Contains(right) ? Writable : null);
        }

        return data;
    }

    // The user, LocalSystem and Administrators, with every right at once, explicit, inherited or inherit-only.
    public static TheoryData<string, string, bool, bool> TrustedAccounts()
    {
        TheoryData<string, string, bool, bool> data = [];
        foreach (string scope in _scopes)
        {
            foreach (string sid in new[] { User, LocalSystem, Administrators, "s-1-5-18", User.ToLowerInvariant() })
            {
                foreach ((bool inherited, bool inheritOnly) in _entryKinds)
                {
                    data.Add(scope, sid, inherited, inheritOnly);
                }
            }
        }

        return data;
    }

    public static TheoryData<string> Scopes() => [.. _scopes];

    [Theory]
    [MemberData(nameof(EachRightAlone))]
    public void Refusal_EachRightAloneForAnotherAccount_RefusesByTheRuleOfTheScope(
        string scope, int right, string? expected)
    {
        Assert.Equal(expected, Refusal(scope, Allow(OtherUser, right)));
        Assert.Equal(expected, Refusal(scope, Allow(Everyone, right)));
        Assert.Equal(expected, Refusal(scope, Allow(Everyone, right, inherited: true)));
    }

    [Theory]
    [MemberData(nameof(TrustedAccounts))]
    public void Refusal_TheUserSystemOrAdministratorsWithEveryRight_NeverCount(
        string scope, string sid, bool inherited, bool inheritOnly)
    {
        Assert.Null(Refusal(scope, Allow(sid, FullControl | GenericAll | GenericWrite, inherited, inheritOnly)));
        Assert.Null(Refusal(scope, Allow(sid, -1, inherited, inheritOnly)));
    }

    [Theory]
    [MemberData(nameof(Scopes))]
    public void Refusal_AnEmptyDaclOwnedByTheUser_Passes(string scope) =>
        Assert.Null(Refusal(scope, []));

    [Fact]
    public void Refusal_EveryoneModifyOnThePark_IsRefused()
    {
        Assert.Equal(Writable, Refusal("Park", Allow(Everyone, Modify)));
        Assert.Equal(ParkedWritable, Refusal("Parked", Allow(Everyone, Modify)));
        Assert.Equal(Writable, Refusal("File", Allow(Everyone, Modify)));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Allow(Everyone, Modify)));
    }

    [Fact]
    public void Refusal_AStockUserProfilePark_Passes()
    {
        Entry[] profile =
        [
            Allow(LocalSystem, FullControl, inherited: true),
            Allow(Administrators, FullControl, inherited: true),
            Allow(User, FullControl, inherited: true),
            Allow(LocalSystem, GenericAll, inherited: true, inheritOnly: true),
            Allow(Administrators, GenericAll, inherited: true, inheritOnly: true),
            Allow(User, GenericAll, inherited: true, inheritOnly: true),
        ];

        Assert.Null(Refusal("Park", profile));
        Assert.Null(Refusal("Parked", profile));
        Assert.Null(Refusal("File", profile));
        Assert.Null(Refusal("Ancestor", profile));
    }

    [Fact]
    public void Refusal_TheStockRootOfTheSystemDriveAsAnAncestor_Passes()
    {
        Entry[] root =
        [
            Allow(Administrators, FullControl),
            Allow(Administrators, GenericAll, inheritOnly: true),
            Allow(LocalSystem, FullControl),
            Allow(LocalSystem, GenericAll, inheritOnly: true),
            Allow(Users, ReadAndExecute),
            Allow(AuthenticatedUsers, AppendData),
            Allow(AuthenticatedUsers, WriteData),
            Allow(AuthenticatedUsers, Modify, inheritOnly: true),
        ];

        Assert.Null(Refusal("Ancestor", root, owner: TrustedInstaller));
        Assert.Null(Refusal("Ancestor", root, owner: LocalSystem));
    }

    [Fact]
    public void Refusal_EveryoneWithDeleteOnAnAncestor_IsRefused()
    {
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Allow(Everyone, Delete)));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Allow(Everyone, Delete, inherited: true)));
        Assert.Equal(
            ForeignAncestor,
            Refusal("Ancestor", Allow(Users, ReadAndExecute), Allow(Everyone, Delete), owner: TrustedInstaller));
    }

    [Fact]
    public void Refusal_AnInheritOnlyEntry_CountsOnTheParkButNotOnAnAncestor()
    {
        Entry entry = Allow(OtherUser, GenericAll, inherited: true, inheritOnly: true);

        Assert.Equal(Writable, Refusal("Park", entry));
        Assert.Equal(ParkedWritable, Refusal("Parked", entry));
        Assert.Equal(Writable, Refusal("File", entry));
        Assert.Null(Refusal("Ancestor", entry));
        Assert.Null(Refusal("Ancestor", Allow(Everyone, FullControl, inheritOnly: true)));
        Assert.Equal(Writable, Refusal("Park", Allow(Everyone, WriteData, inheritOnly: true)));
    }

    [Fact]
    public void Refusal_OnAFile_ReadAndExecuteForUsersPasses_WriteForEveryoneIsRefused()
    {
        Assert.Null(Refusal("File", Allow(Users, ReadAndExecute, inherited: true)));
        Assert.Null(Refusal("File", Allow(Everyone, Execute)));
        Assert.Equal(Writable, Refusal("File", Allow(Everyone, WriteData)));
        Assert.Equal(Writable, Refusal("File", Allow(Users, ReadAndExecute), Allow(Everyone, WriteData)));

        // The bit that is "delete child" on a directory is the right to execute a file.
        Assert.Null(Refusal("File", Allow(Everyone, DeleteChild)));
        Assert.Equal(Writable, Refusal("Park", Allow(Everyone, DeleteChild)));
    }

    [Fact]
    public void Refusal_CreatorOwner_IsTheUserOnlyOnAnInheritOnlyEntry()
    {
        Assert.Null(Refusal("Park", Allow(CreatorOwner, GenericAll, inherited: true, inheritOnly: true)));
        Assert.Null(Refusal("Parked", Allow(CreatorOwner, GenericAll, inheritOnly: true)));

        Assert.Equal(Writable, Refusal("Park", Allow(CreatorOwner, FullControl)));
        Assert.Equal(ParkedWritable, Refusal("Parked", Allow(CreatorOwner, FullControl, inherited: true)));
        Assert.Equal(Writable, Refusal("File", Allow(CreatorOwner, WriteData)));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Allow(CreatorOwner, Delete)));
        Assert.Null(Refusal("Ancestor", Allow(CreatorOwner, GenericAll, inheritOnly: true)));
    }

    [Fact]
    public void Refusal_ADenyEntry_IsIgnored()
    {
        Assert.Null(Refusal("Park", Deny(Everyone, FullControl)));
        Assert.Null(Refusal("Ancestor", Deny(Everyone, FullControl)));

        // A deny does not rescue an allow either: the rule fails closed.
        Assert.Equal(Writable, Refusal("Park", Deny(Everyone, WriteData), Allow(Everyone, WriteData)));
        Assert.Equal(Writable, Refusal("Park", Allow(Everyone, WriteData), Deny(Everyone, WriteData)));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Deny(Everyone, Delete), Allow(Everyone, Delete)));
    }

    [Fact]
    public void Refusal_TheOwnerOfThePark_MustBeTheUser()
    {
        Assert.Equal(Foreign, Refusal("Park", [], owner: OtherUser));
        Assert.Equal(ParkedForeign, Refusal("Parked", [], owner: OtherUser));
        Assert.Equal(Foreign, Refusal("File", [], owner: OtherUser));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", [], owner: OtherUser));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", [], owner: Everyone));

        foreach (string owner in new[] { TrustedInstaller, LocalSystem, Administrators })
        {
            Assert.Equal(Foreign, Refusal("Park", [], owner: owner));
            Assert.Equal(ParkedForeign, Refusal("Parked", [], owner: owner));
            Assert.Equal(Foreign, Refusal("File", [], owner: owner));
            Assert.Null(Refusal("Ancestor", [], owner: owner));
        }

        Assert.Null(Refusal("Park", [], owner: User.ToLowerInvariant()));
        Assert.Null(Refusal("Ancestor", [], owner: User));
    }

    [Fact]
    public void Refusal_AForeignOwnerAndAGrant_GivesTheReasonOfTheOwner()
    {
        Assert.Equal(Foreign, Refusal("Park", [Allow(Everyone, Modify)], owner: OtherUser));
        Assert.Equal(ParkedForeign, Refusal("Parked", [Allow(Everyone, Modify)], owner: OtherUser));
    }

    [Fact]
    public void Refusal_TheGenericBits_StandForTheRightsTheyMapTo()
    {
        Assert.Equal(Writable, Refusal("Park", Allow(Everyone, GenericWrite | GenericRead)));
        Assert.Equal(Writable, Refusal("File", Allow(Everyone, GenericWrite)));
        Assert.Null(Refusal("Ancestor", Allow(Everyone, GenericWrite | GenericRead | GenericExecute)));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Allow(Everyone, GenericAll)));
        Assert.Null(Refusal("Park", Allow(Everyone, GenericRead | GenericExecute)));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Allow(Everyone, -1)));
    }

    [Fact]
    public void Refusal_AnEntryWithoutASid_CountsAsAnotherAccount()
    {
        Assert.Equal(Writable, Refusal("Park", Allow(string.Empty, WriteData)));
        Assert.Equal(ForeignAncestor, Refusal("Ancestor", Allow(string.Empty, Delete)));
    }

    // Fail closed: no user SID or no owner SID gives the reason of a foreign owner of the scope, whatever the DACL.
    [Theory]
    [InlineData("Park", Foreign)]
    [InlineData("Parked", ParkedForeign)]
    [InlineData("File", Foreign)]
    [InlineData("Ancestor", ForeignAncestor)]
    public void Refusal_ANullOrEmptyUserOrOwnerSid_IsRefusedAsForeign(string scope, string expected)
    {
        Entry[] clean = [Allow(LocalSystem, FullControl)];
        WindowsDacl.Scope parsed = Enum.Parse<WindowsDacl.Scope>(scope);

        Assert.Equal(expected, ParkDirGuard.WindowsDaclRefusal(clean, userSid: null, ownerSid: User, parsed));
        Assert.Equal(expected, ParkDirGuard.WindowsDaclRefusal(clean, userSid: User, ownerSid: null, parsed));
        Assert.Equal(expected, ParkDirGuard.WindowsDaclRefusal(clean, userSid: null, ownerSid: null, parsed));
        Assert.Equal(expected, ParkDirGuard.WindowsDaclRefusal(clean, userSid: string.Empty, ownerSid: User, parsed));
        Assert.Equal(expected, ParkDirGuard.WindowsDaclRefusal(clean, userSid: User, ownerSid: string.Empty, parsed));
        Assert.Equal(
            expected,
            ParkDirGuard.WindowsDaclRefusal(clean, userSid: string.Empty, ownerSid: string.Empty, parsed));
    }

    [Fact]
    public void Refusal_NullEntries_Throws()
    {
        _ = Assert.Throws<ArgumentNullException>(
            () => ParkDirGuard.WindowsDaclRefusal(entries: null!, User, User, WindowsDacl.Scope.Park));
    }

    private static Entry Allow(string sid, int rights, bool inherited = false, bool inheritOnly = false) =>
        (sid, rights, inherited, inheritOnly, true);

    private static Entry Deny(string sid, int rights) => (sid, rights, false, false, false);

    private static string? Refusal(string scope, params Entry[] entries) => Refusal(scope, entries, User);

    private static string? Refusal(string scope, Entry[] entries, string owner) =>
        ParkDirGuard.WindowsDaclRefusal(entries, User, owner, Enum.Parse<WindowsDacl.Scope>(scope));

    private static string? Refusal(string scope, Entry first, Entry second, string owner) =>
        Refusal(scope, [first, second], owner);
}
