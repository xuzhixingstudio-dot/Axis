using System.Security.AccessControl;
using System.Security.Principal;

namespace UniHub.Daemon;

// The host supplies this boundary. A plugin cannot choose either path or policy.
public interface ITrustedPluginRoot
{
    string DirectoryPath { get; }
    void RequireAdministratorProtection(FileSystemInfo item);
}

internal sealed class InstalledPluginRoot : ITrustedPluginRoot
{
    public string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "Plugins");

    private const FileSystemRights Mutation = FileSystemRights.Write | FileSystemRights.Delete |
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions |
        FileSystemRights.TakeOwnership;

    private static bool Trusted(IdentityReference? sid) => sid is SecurityIdentifier id &&
        (id.IsWellKnown(WellKnownSidType.LocalSystemSid) || id.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
        || id.Value == "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"); // TrustedInstaller

    public void RequireAdministratorProtection(FileSystemInfo item)
    {
        FileSystemSecurity acl = item is DirectoryInfo dir ? dir.GetAccessControl() : ((FileInfo)item).GetAccessControl();
        if (!Trusted(acl.GetOwner(typeof(SecurityIdentifier))) ||
            new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl is null)
            throw new UnauthorizedAccessException(item.FullName);
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow &&
                !rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly) &&
                (rule.FileSystemRights & Mutation) != 0 && !Trusted(rule.IdentityReference))
                throw new UnauthorizedAccessException(item.FullName);
    }

    internal static void RejectLink(FileSystemInfo item)
    {
        if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException($"Reparse point: {item.FullName}");
    }

    internal TrustedPluginRegistry Discover()
    {
        var install = new DirectoryInfo(AppContext.BaseDirectory);
        for (var parent = install; parent != null; parent = parent.Parent) RejectLink(parent);
        RequireAdministratorProtection(install);
        var catalog = new FileInfo(Path.Combine(install.FullName, "trusted-plugins.json"));
        if (!catalog.Exists) return new(this, []);
        RejectLink(catalog);
        RequireAdministratorProtection(catalog);
        var entries = TrustedPluginRegistry.Parse<TrustedPlugin[]>(File.ReadAllBytes(catalog.FullName));
        return new(this, entries);
    }
}
