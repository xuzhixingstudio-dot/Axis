using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace UniHub.Core.Setup;

internal static class ProtectedDeployment
{
    internal const string Helper = "UniHub.SetupHelper.exe";
    internal const string Script = "install-daemon.ps1";
    internal const string Channel = "UniHub.Setup.";
    private const string Administrators = "S-1-5-32-544";
    private const string SystemSid = "S-1-5-18";
    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    internal static bool AtLocation(string? path, string root, string name) =>
        Path.IsPathFullyQualified(root) && !root.StartsWith(@"\\", StringComparison.Ordinal) &&
        string.Equals(path, Path.Combine(root, name), StringComparison.OrdinalIgnoreCase);

    internal static void RequirePlain(FileSystemInfo item)
    {
        item.Refresh();
        if (!item.Exists || item.LinkTarget != null || item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("UnsafePath");
    }

    internal static void CheckParents(DirectoryInfo? directory)
    {
        for (; directory != null; directory = directory.Parent) RequirePlain(directory);
    }

    [SupportedOSPlatform("windows")]
    internal static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "UniHub");

    [SupportedOSPlatform("windows")]
    internal static void Validate(string process)
    {
        var root = new DirectoryInfo(Root);
        if (!AtLocation(Environment.ProcessPath, Root, process) ||
            !AtLocation(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), root.Parent!.FullName, "UniHub"))
            throw new InvalidDataException("Portable");
        CheckParents(root);
        ValidateAcl(root.Parent);
        ValidateTree(root);
        foreach (var name in new[] { "UniHub.Host.exe", "UniHub.Daemon.exe" })
            RequirePlain(new FileInfo(Path.Combine(Root, name)));
        VerifySetupFiles(Root);
    }

    internal static void VerifySetupFiles(string directory)
    {
        string[] files = [Helper, "UniHub.SetupHelper.dll", "UniHub.SetupHelper.runtimeconfig.json",
            "UniHub.SetupHelper.deps.json", Script, "uninstall-daemon.ps1"];
        var manifest = File.ReadAllLines(Path.Combine(directory, "UniHub.SetupHelper.sha256"));
        if (manifest.Length != files.Length) throw new InvalidDataException("InvalidSetupManifest");
        foreach (var name in files)
        {
            using var file = File.OpenRead(Path.Combine(directory, name));
            if (file.Length == 0 || !manifest.Contains($"{Convert.ToHexString(SHA256.HashData(file))}  {name}"))
                throw new InvalidDataException("ChangedSetupFile");
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ValidateTree(FileSystemInfo item)
    {
        RequirePlain(item);
        ValidateAcl(item);
        if (item is DirectoryInfo dir)
            foreach (var child in dir.EnumerateFileSystemInfos()) ValidateTree(child);
    }

    [SupportedOSPlatform("windows")]
    internal static void ValidateAcl(FileSystemInfo item, bool staging = false)
    {
        bool Trusted(string? sid) => sid is Administrators or SystemSid || !staging && sid == TrustedInstaller;
        FileSystemSecurity acl = item is DirectoryInfo dir ? dir.GetAccessControl() : ((FileInfo)item).GetAccessControl();
        var descriptor = new RawSecurityDescriptor(acl.GetSecurityDescriptorBinaryForm(), 0);
        if (!Trusted(descriptor.Owner?.Value) || descriptor.DiscretionaryAcl == null)
            throw new InvalidDataException("UnsafeOwner");
        const int mutate = (int)(FileSystemRights.Write | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles |
            FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership) | 0x50000000;
        foreach (GenericAce ace in descriptor.DiscretionaryAcl)
        {
            if ((ace.AceFlags & AceFlags.InheritOnly) != 0) continue;
            if (ace is not QualifiedAce rule || rule.AceQualifier == AceQualifier.AccessAllowed &&
                (rule.AccessMask & mutate) != 0 && !Trusted(rule.SecurityIdentifier.Value))
                throw new InvalidDataException("UnsafePermissions");
        }
    }

    // A locked installer must never leave an admin-only subtree in the directory
    // that the unprivileged Host enumerates to verify its installation.
    internal static DirectoryInfo NewStagePath(DirectoryInfo installation) =>
        new(Path.Combine(installation.Parent!.FullName, ".UniHub-Setup-" + Guid.NewGuid().ToString("N")));

    [SupportedOSPlatform("windows")]
    internal static DirectoryInfo CreateStage()
    {
        var stage = NewStagePath(new DirectoryInfo(Root));
        CheckParents(stage.Parent);
        ValidateAcl(stage.Parent!);
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        security.SetOwner(new SecurityIdentifier(Administrators));
        foreach (var sid in new[] { Administrators, SystemSid })
            security.AddAccessRule(new(new SecurityIdentifier(sid), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        stage.Create(security);
        CheckParents(stage);
        ValidateAcl(stage, staging: true);
        return stage;
    }

    internal static int InstallerExitCode(int code) => code switch
    {
        0 or 3010 or 1641 => code, 1223 or 1602 => 1223, _ => 1
    };

    internal static void CleanupStage(Action remove)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { remove(); return; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                InvalidDataException or System.Security.SecurityException)
            {
                // Retry transient sharing violations only. Never follow a changed
                // path or replace the installer's result with a cleanup error.
                if (attempt == 3 || error is InvalidDataException or System.Security.SecurityException)
                {
                    Trace.TraceWarning("Setup staging cleanup failed: {0}", error.GetType().Name);
                    return;
                }
                Thread.Sleep(50 << attempt);
            }
        }
    }

    [SupportedOSPlatform("windows")]
    internal static FileStream CreateInstaller(string path)
    {
        var security = new FileSecurity();
        security.SetAccessRuleProtection(true, false);
        security.SetOwner(new SecurityIdentifier(Administrators));
        foreach (var sid in new[] { Administrators, SystemSid })
            security.AddAccessRule(new(new SecurityIdentifier(sid), FileSystemRights.FullControl, AccessControlType.Allow));
        return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write, FileShare.None,
            65536, FileOptions.Asynchronous, security);
    }

    [SupportedOSPlatform("windows")]
    internal static bool DriverVersionAllowed(bool installing)
    {
        // Refuse to replace a newer or unrecognised DriverStore installation.
        using var driver = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
        if (driver == null) return installing;
        const string prefix = @"\SystemRoot\System32\DriverStore\FileRepository\pawnio.inf_amd64_";
        if (driver.GetValue("ImagePath") is not string image || !image.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !image.EndsWith(@"\PawnIO.sys", StringComparison.OrdinalIgnoreCase) || image.Length <= prefix.Length + 11 ||
            !image[prefix.Length..^11].All(char.IsAsciiHexDigit)) return false;
        var path = Path.Combine(Environment.SystemDirectory, image[@"\SystemRoot\System32\".Length..]);
        var v = FileVersionInfo.GetVersionInfo(path);
        var file = new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart);
        var product = new Version(v.ProductMajorPart, v.ProductMinorPart, v.ProductBuildPart);
        return installing ? file <= SetupRelease.Current.Version && product <= SetupRelease.Current.Version :
            SetupRelease.IsSupported(file) && SetupRelease.IsSupported(product);
    }
}
