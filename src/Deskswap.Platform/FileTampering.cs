using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Deskswap.Platform;

/// <summary>
/// Tells whether programs with normal rights could replace an app's files (design §6.4). An app that Windows starts as
/// administrator without asking hands its rights to whoever can do that.
/// </summary>
internal static class FileTampering
{
    private const FileSystemRights GenericAll = (FileSystemRights)0x10000000;
    private const FileSystemRights GenericWrite = (FileSystemRights)0x40000000;

    /// <summary>The rights that let someone move, delete or take over a file or folder.</summary>
    private const FileSystemRights Replace = FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | GenericAll;

    /// <summary>Those, and the ones that let someone change a file, or add one to a folder (a DLL beside the app).</summary>
    private const FileSystemRights Change = Replace | FileSystemRights.WriteData | FileSystemRights.AppendData | GenericWrite;

    // Only accounts that already have full rights. Administrators' own programs run without this group until elevated.
    private static readonly SecurityIdentifier[] Trusted =
    [
        new(WellKnownSidType.LocalSystemSid, null),
        new(WellKnownSidType.BuiltinAdministratorsSid, null),
        new("S-1-3-4"), // OWNER RIGHTS: the owner, which is checked by itself.
        new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"), // TrustedInstaller
    ];

    /// <summary>Tells whether programs with normal rights can change an app's folder, or swap it for another.</summary>
    /// <param name="executable">The full path of the app's executable.</param>
    /// <returns><see langword="true"/> also when that can't be ruled out.</returns>
    public static bool IsPossible(string executable)
    {
        try
        {
            if (Path.GetDirectoryName(executable) is not { } folder || executable.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return true; // On a network share, others decide who writes.
            }

            // The folders above first: they are few, and usually settle it.
            for (var above = new DirectoryInfo(folder).Parent; above is not null; above = above.Parent)
            {
                if (IsLink(above) || Allows(above.GetAccessControl(), Replace))
                {
                    return true;
                }
            }

            var app = new DirectoryInfo(folder);
            return IsLink(app)
                || Allows(app.GetAccessControl(), Change)
                || app.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false })
                    .Any(entry => IsLink(entry) || Allows(entry is DirectoryInfo inner ? inner.GetAccessControl() : ((FileInfo)entry).GetAccessControl(), Change));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException or NotSupportedException)
        {
            return true;
        }
    }

    /// <summary>Tells whether a file's or folder's permissions give any of some rights to an account that isn't trusted.</summary>
    /// <param name="security">The permissions.</param>
    /// <param name="folderAbove">Whether it is a folder above the app's, where adding files does no harm.</param>
    /// <returns><see langword="true"/> if they do.</returns>
    internal static bool IsOpen(FileSystemSecurity security, bool folderAbove) => Allows(security, folderAbove ? Replace : Change);

    private static bool Allows(FileSystemSecurity security, FileSystemRights rights)
    {
        // An owner can always change the permissions.
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !Trusted.Contains(owner))
        {
            return true;
        }

        return security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Any(rule => rule.AccessControlType == AccessControlType.Allow
                && !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)
                && (rule.FileSystemRights & rights) != 0
                && !Trusted.Contains((SecurityIdentifier)rule.IdentityReference));
    }

    private static bool IsLink(FileSystemInfo entry) => entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
