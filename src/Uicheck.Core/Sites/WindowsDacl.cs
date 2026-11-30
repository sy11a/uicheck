using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Uicheck.Core.Sites;

/// <summary>
/// The rule of the owner and the DACL of a directory or a file on Windows, on plain values so
/// that it needs no Windows type, and the readers that take the plain values from Windows.
/// It depends on no other namespace of the core, and it lives with the state of the login,
/// the lowest place the state directory, the park and the run already stand on: the root of
/// the core stands on the sites, so it would close a cycle. The rule gives a neutral answer,
/// and each caller says it in its own line.
/// </summary>
internal static class WindowsDacl
{
    // The rights of an entry of a DACL on Windows, by the numbers of FileSystemRights and of
    // the generic bits of an access mask, so that the rule needs no Windows type.
    private const int WriteDataRight = 0x2;
    private const int AppendDataRight = 0x4;
    private const int WriteExtendedAttributesRight = 0x10;
    private const int DeleteChildRight = 0x40;
    private const int WriteAttributesRight = 0x100;
    private const int DeleteRight = 0x10000;
    private const int ChangePermissionsRight = 0x40000;
    private const int TakeOwnershipRight = 0x80000;
    private const int GenericAllRight = 0x10000000;
    private const int GenericWriteRight = 0x40000000;

    // The rights that let an account change what is in a directory or the directory
    // itself: add a file or a directory in it, delete what is in it, delete it, set its DACL
    // or take it, or write its attributes or its extended attributes: the right to write the
    // attributes lets an account set a reparse point on an empty directory, a mount point
    // that sends the park elsewhere. GENERIC_ALL and GENERIC_WRITE stand for the write
    // rights in an entry that is not mapped yet.
    private const int WriteRights =
        WriteDataRight | AppendDataRight | WriteExtendedAttributesRight | DeleteChildRight |
        WriteAttributesRight | DeleteRight |
        ChangePermissionsRight | TakeOwnershipRight | GenericAllRight | GenericWriteRight;

    // The rights that let an account change a file: write it, append to it, write its
    // attributes or its extended attributes (a reparse point among them), delete it, set
    // its DACL or take it. A file has no "delete child": the same bit is the right to
    // execute it, which a stock DACL grants every user and which changes nothing.
    private const int FileWriteRights =
        WriteDataRight | AppendDataRight | WriteExtendedAttributesRight | WriteAttributesRight |
        DeleteRight | ChangePermissionsRight | TakeOwnershipRight | GenericAllRight | GenericWriteRight;

    // The rights on an ancestor of the directory of the park that let an account replace
    // the park: delete what is in the ancestor (the next directory on the way goes,
    // whatever its own DACL says), or delete the ancestor, set its DACL or take it (the
    // three lead to deleting it, or renaming it away, and a tree of the account in its
    // place). Adding a file or a directory to an ancestor only adds a sibling: the name of
    // the park is taken, so it stays the park. GENERIC_WRITE maps to no right of these,
    // GENERIC_ALL to all of them.
    private const int ReplaceRights =
        DeleteChildRight | DeleteRight | ChangePermissionsRight | TakeOwnershipRight | GenericAllRight;

    // The rights on the root of a volume that let an account replace the park: those of
    // any ancestor but the right to delete it. A root of a volume cannot be deleted or
    // renamed, so that right replaces nothing; a stock system drive grants it every
    // signed-in user (Modify). Deleting what is in it, setting its DACL or taking it still
    // replace the park.
    private const int RootReplaceRights = ReplaceRights & ~DeleteRight;

    // The well-known accounts of the rule on Windows, as the text of their security
    // identifiers: LocalSystem, the Administrators group, CREATOR OWNER and TrustedInstaller,
    // the service that owns the files of the system and the root of the system drive.
    private const string LocalSystemSid = "S-1-5-18";
    private const string AdministratorsSid = "S-1-5-32-544";
    private const string CreatorOwnerSid = "S-1-3-0";
    private const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    // The account a null DACL grants full control to on Windows, Everyone, and the access
    // mask of full control (FileSystemRights.FullControl).
    private const string EveryoneSid = "S-1-1-0";
    private const int FullControlMask = 0x1F01FF;

    /// <summary>
    /// Which rule of the DACL applies: the one of the directory of the park itself, of
    /// <c>parked</c> and <c>parked/pending</c>, of an ancestor of the directory of the park,
    /// or of a file (inside the park, or the file of the state of the login).
    /// </summary>
    internal enum Scope
    {
        /// <summary>
        /// The directory of the park itself.
        /// </summary>
        Park,

        /// <summary>
        /// <c>parked</c> or <c>parked/pending</c>.
        /// </summary>
        Parked,

        /// <summary>
        /// An ancestor of the directory of the park.
        /// </summary>
        Ancestor,

        /// <summary>
        /// An ancestor of the directory of the park that is the root of a local volume
        /// (<c>C:\</c>, <c>\\?\Volume{...}\</c>): the rule of an ancestor, but the right to
        /// delete it does not count, since a root of a volume cannot be deleted or renamed.
        /// </summary>
        RootAncestor,

        /// <summary>
        /// A file: the write rights of a file, which has no "delete child" (the same bit on
        /// a file is the right to execute it).
        /// </summary>
        File,
    }

    /// <summary>
    /// Why the rule refuses a directory or a file: the caller says it in its own line.
    /// </summary>
    internal enum Refusal
    {
        /// <summary>
        /// The owner does not pass, or there is no user or no owner to tell.
        /// </summary>
        ForeignOwner,

        /// <summary>
        /// An allow entry grants a right of the rule to another account.
        /// </summary>
        GrantsOthers,
    }

    /// <summary>
    /// The decision of the rule on plain values, so that it needs no Windows type. The owner
    /// must be the user that runs now (on an ancestor: the user, LocalSystem, the
    /// Administrators group or TrustedInstaller, the owner Windows gives the root of the
    /// system drive), and no allow entry may grant a right of the rule to another account:
    /// an account that is neither the user, nor LocalSystem, nor the Administrators group.
    /// On the park and on <c>parked</c> the rights are the write rights, and an inherit-only
    /// entry counts too: a file the park writes there would get it. Only on such an entry is
    /// CREATOR OWNER the user: it becomes the account that makes the file. On a file the
    /// rights are the write rights of a file, which has no "delete child" (the same bit is
    /// the right to execute it), and the owner must be the user. On an ancestor the rights
    /// are those that replace the park (delete what is in it, delete it, set its DACL, take
    /// it), and only the entries that apply to the ancestor itself count: adding to it only
    /// adds a sibling, which the root of a stock system drive grants every signed-in user. On
    /// the root of a local volume the right to delete it does not count either: such a root
    /// cannot be deleted or renamed, and a stock system drive grants that right every
    /// signed-in user too (Modify). A deny entry is not weighed: the rule fails closed. Whether an entry is inherited is not
    /// weighed either: an inherited grant is a grant.
    /// </summary>
    /// <param name="entries">
    /// The entries of the DACL: the security identifier of the account as text, the access
    /// mask (the generic bits too), whether it is inherited, whether it is inherit-only and
    /// whether it allows.
    /// </param>
    /// <param name="userSid">The security identifier of the user that runs now, or null.</param>
    /// <param name="ownerSid">The security identifier of the owner, or null.</param>
    /// <param name="scope">Which rule applies.</param>
    /// <returns>Why it is refused, or null when it passes.</returns>
    internal static Refusal? Decide(
        IReadOnlyList<(string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow)> entries,
        string? userSid,
        string? ownerSid,
        Scope scope)
    {
        ArgumentNullException.ThrowIfNull(entries);

        bool ancestor = scope is Scope.Ancestor or Scope.RootAncestor;

        // There is no user to tell from the others, or no owner: it is no proof.
        if (string.IsNullOrEmpty(userSid) || string.IsNullOrEmpty(ownerSid) ||
            !OwnerPasses(ownerSid, userSid, ancestor))
        {
            return Refusal.ForeignOwner;
        }

        return GrantsOthers(entries, userSid, scope) ? Refusal.GrantsOthers : null;
    }

    /// <summary>
    /// The rule of a directory or a file on Windows, on its path: its owner and its DACL are
    /// read into plain values, and the decision is taken on them.
    /// </summary>
    /// <param name="path">The directory or the file.</param>
    /// <param name="scope">Which rule applies.</param>
    /// <returns>Why it is refused, or null when it passes.</returns>
    [SupportedOSPlatform("windows")]
    internal static Refusal? Check(string path, Scope scope) =>
        Decide(Entries(path), CurrentUserSid(), OwnerSid(path), scope);

    /// <summary>
    /// The rule of a file on Windows, on the handle of the open file: what the path showed
    /// may have been swapped since.
    /// </summary>
    /// <param name="stream">The open file.</param>
    /// <returns>Why it is refused, or null when it passes.</returns>
    [SupportedOSPlatform("windows")]
    internal static Refusal? Check(FileStream stream) =>
        Decide(Entries(stream), CurrentUserSid(), OwnerSid(stream), Scope.File);

    /// <summary>
    /// Tells whether the path belongs to the user that runs now on Windows: its owner is the
    /// user. An elevated process, whose new objects Windows gives to the Administrators
    /// group, is refused before it gets here.
    /// </summary>
    /// <param name="path">The directory or the file.</param>
    /// <returns>True when the owner is the user that runs now.</returns>
    [SupportedOSPlatform("windows")]
    internal static bool BelongsToCurrentUser(string path)
    {
        return CurrentUserSid() is { } user &&
            string.Equals(OwnerSid(path), user, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tells whether the open file belongs to the user that runs now on Windows, read on its
    /// handle.
    /// </summary>
    /// <param name="stream">The open file.</param>
    /// <returns>True when the owner is the user that runs now.</returns>
    [SupportedOSPlatform("windows")]
    internal static bool BelongsToCurrentUser(FileStream stream)
    {
        return CurrentUserSid() is { } user &&
            string.Equals(OwnerSid(stream), user, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The security identifier of the user that runs now on Windows, as text.
    /// </summary>
    /// <returns>The security identifier, or null when the process has none.</returns>
    [SupportedOSPlatform("windows")]
    internal static string? CurrentUserSid()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value;
    }

    /// <summary>
    /// The owner of the directory or the file on Windows as the text of its security
    /// identifier.
    /// </summary>
    /// <param name="path">The directory or the file.</param>
    /// <returns>The security identifier, or null when it is none.</returns>
    [SupportedOSPlatform("windows")]
    internal static string? OwnerSid(string path)
    {
        IdentityReference? owner = Security(path, AccessControlSections.Owner)
            .GetOwner(typeof(SecurityIdentifier));
        return (owner as SecurityIdentifier)?.Value;
    }

    /// <summary>
    /// The owner of the open file on Windows, read on its handle, as the text of its
    /// security identifier.
    /// </summary>
    /// <param name="stream">The open file.</param>
    /// <returns>The security identifier, or null when it is none.</returns>
    [SupportedOSPlatform("windows")]
    internal static string? OwnerSid(FileStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        IdentityReference? owner = stream.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        return (owner as SecurityIdentifier)?.Value;
    }

    /// <summary>
    /// The DACL of the directory or the file on Windows as plain values, every entry of the
    /// raw DACL in its order: the security identifier of the account as text, the access
    /// mask as it stands in the entry (the generic bits too), whether it is inherited,
    /// whether it is inherit-only and whether it allows. A null DACL comes out as full
    /// control for Everyone; an entry other than a plain allow or deny is refused.
    /// </summary>
    /// <param name="path">The directory or the file.</param>
    /// <returns>The entries of the DACL.</returns>
    [SupportedOSPlatform("windows")]
    internal static List<(string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow)> Entries(
        string path) =>
        Dacl(Security(path, AccessControlSections.Access));

    /// <summary>
    /// The DACL of the open file on Windows, read on its handle, as the entries of a path:
    /// what the path showed may have been swapped since.
    /// </summary>
    /// <param name="stream">The open file.</param>
    /// <returns>The entries of the DACL.</returns>
    [SupportedOSPlatform("windows")]
    internal static List<(string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow)> Entries(
        FileStream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Dacl(stream.GetAccessControl());
    }

    // Tells whether the owner passes: the user that runs now, or on an ancestor the user or
    // the system.
    private static bool OwnerPasses(string ownerSid, string userSid, bool ancestor)
    {
        if (!ancestor)
        {
            return SameSid(ownerSid, userSid);
        }

        return IsUserOrSystem(ownerSid, userSid) || SameSid(ownerSid, TrustedInstallerSid);
    }

    // Tells whether an allow entry of the DACL grants a right of the rule to another
    // account: the write rights on the park and on parked, the write rights of a file on a
    // file, the rights that replace the park on an ancestor (on the root of a volume without
    // the right to delete it), where an inherit-only entry does not apply.
    private static bool GrantsOthers(
        IReadOnlyList<(string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow)> entries,
        string userSid,
        Scope scope)
    {
        bool ancestor = scope is Scope.Ancestor or Scope.RootAncestor;
        int rights = scope switch
        {
            Scope.Ancestor => ReplaceRights,
            Scope.RootAncestor => RootReplaceRights,
            Scope.File => FileWriteRights,
            _ => WriteRights,
        };
        foreach ((string sid, int granted, bool _, bool inheritOnly, bool isAllow) in entries)
        {
            if (!isAllow || (granted & rights) is 0 || (inheritOnly && ancestor))
            {
                continue;
            }

            if (!IsUserOrSystem(sid, userSid) && !(inheritOnly && SameSid(sid, CreatorOwnerSid)))
            {
                return true;
            }
        }

        return false;
    }

    // Tells whether the account is the user that runs now, LocalSystem or the Administrators
    // group: they may write everywhere, so a grant to them is no grant to another user.
    private static bool IsUserOrSystem(string sid, string userSid) =>
        SameSid(sid, userSid) || SameSid(sid, LocalSystemSid) || SameSid(sid, AdministratorsSid);

    // Two security identifiers as text are the same: the letter S may come in either case.
    private static bool SameSid(string sid, string other) =>
        sid.Length > 0 && string.Equals(sid, other, StringComparison.OrdinalIgnoreCase);

    // The entries of the DACL of a security descriptor as plain values (see Entries), read
    // from the raw DACL: the list of the platform skips the entries it does not know, a
    // callback (conditional) entry among them, which may grant another account a write. An
    // entry that is neither a plain allow nor a plain deny entry cannot be weighed, so the
    // DACL is refused as one that cannot be read: the rule fails closed. A null DACL is full
    // control for Everyone, the way the platform gives it.
    [SupportedOSPlatform("windows")]
    private static List<(string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow)> Dacl(
        FileSystemSecurity security)
    {
        RawSecurityDescriptor descriptor = new(security.GetSecurityDescriptorBinaryForm(), 0);
        List<(string Sid, int Rights, bool IsInherited, bool InheritOnly, bool IsAllow)> entries = [];
        RawAcl? dacl = descriptor.DiscretionaryAcl;
        if (dacl is null)
        {
            entries.Add((EveryoneSid, FullControlMask, false, false, true));
            return entries;
        }

        foreach (GenericAce ace in dacl)
        {
            if (ace is not CommonAce common ||
                ace.AceType is not (AceType.AccessAllowed or AceType.AccessDenied))
            {
                throw new UnauthorizedAccessException("the DACL holds an entry the rule cannot weigh");
            }

            entries.Add((
                common.SecurityIdentifier.Value,
                common.AccessMask,
                common.AceFlags.HasFlag(AceFlags.Inherited),
                common.AceFlags.HasFlag(AceFlags.InheritOnly),
                common.AceType is AceType.AccessAllowed));
        }

        return entries;
    }

    // The security descriptor of the file or the directory on Windows, in the sections.
    [SupportedOSPlatform("windows")]
    private static FileSystemSecurity Security(string path, AccessControlSections sections)
    {
        if (File.Exists(path))
        {
            return new FileInfo(path).GetAccessControl(sections);
        }

        return new DirectoryInfo(path).GetAccessControl(sections);
    }
}
