using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Ipc;

internal static class LocalPipe
{
    private const uint RejectRemoteClients = 8;
    private const uint FirstInstance = 0x80000;
    private const PipeAccessRights ClientRights = PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize;

    internal static SecurityIdentifier LogonSid(WindowsIdentity identity)
    {
        const int tokenLogonSid = 28;
        GetTokenInformation(identity.AccessToken, tokenLogonSid, 0, 0, out int length);
        if (length <= 0) throw new Win32Exception();
        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            if (!GetTokenInformation(identity.AccessToken, tokenLogonSid, buffer, length, out _) ||
                Marshal.ReadInt32(buffer) != 1) throw new Win32Exception();
            return new SecurityIdentifier(Marshal.ReadIntPtr(buffer, IntPtr.Size));
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal static NamedPipeServerStream Listen(string name, SecurityIdentifier logonSid, bool first, bool console = false)
    {
        using var owner = WindowsIdentity.GetCurrent();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        var administrator = console ? new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) : owner.User!;
        acl.SetOwner(administrator);
        acl.AddAccessRule(new(administrator, PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new(logonSid, ClientRights, AccessControlType.Allow));
        var descriptor = acl.GetSecurityDescriptorBinaryForm();
        var pin = GCHandle.Alloc(descriptor, GCHandleType.Pinned);
        try
        {
            var attributes = new SecurityAttributes
            {
                Length = Marshal.SizeOf<SecurityAttributes>(),
                Descriptor = pin.AddrOfPinnedObject()
            };
            var handle = CreateNamedPipeW(@"\\.\pipe\" + name,
                3u | (uint)PipeOptions.Asynchronous | (first ? FirstInstance : 0),
                (uint)PipeTransmissionMode.Byte | RejectRemoteClients, 255, 65536, 65536, 0, ref attributes);
            if (handle.IsInvalid) throw new Win32Exception();
            try { return new(PipeDirection.InOut, true, false, handle); }
            catch { handle.Dispose(); throw; }
        }
        finally { pin.Free(); }
    }

    internal static NamedPipeClientStream Client(string name) =>
        new(".", name, ClientRights, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification,
            HandleInheritability.None);

    internal static bool IsDisplayAgent(NamedPipeClientStream pipe)
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        if (!GetNamedPipeServerSessionId(pipe.SafePipeHandle, out int session) || session != self.SessionId ||
            !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int pid)) return false;
        using var process = OpenProcess(0x1000, false, pid);
        return !process.IsInvalid && Path.Combine(AppContext.BaseDirectory, "UniHub.SessionAgent.exe")
            .Equals(ImagePath(process), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsService(NamedPipeClientStream pipe) =>
        GetNamedPipeServerSessionId(pipe.SafePipeHandle, out int session) && session == 0 &&
        pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner &&
        owner.IsWellKnown(WellKnownSidType.LocalSystemSid);

    internal static bool IsConsole(NamedPipeClientStream pipe)
    {
        using var current = System.Diagnostics.Process.GetCurrentProcess();
        using var self = WindowsIdentity.GetCurrent();
        if (self.User is not { } user || !GetNamedPipeServerSessionId(pipe.SafePipeHandle, out int session) ||
            !ConsolePipeMatches(current.SessionId, new WindowsPrincipal(self).IsInRole(WindowsBuiltInRole.Administrator),
                session, pipe.GetAccessControl(), LogonSid(self)) ||
            !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int pid)) return false;
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, pid);
        return !process.IsInvalid && ConsoleProcessMatches(ImagePath(process), user, () => ReadConsoleToken(process));
    }

    internal static bool ConsolePipeMatches(int clientSession, bool admin, int serverSession,
        PipeSecurity security, SecurityIdentifier logon)
    {
        if (clientSession <= 0 || admin || serverSession != clientSession || !security.AreAccessRulesProtected ||
            security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner ||
            !owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)) return false;

        // Require Listen's two explicit grants, including the interactive half of the UAC pair.
        var dacl = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0).DiscretionaryAcl;
        if (dacl is not { Count: 2 }) return false;
        bool Grants(SecurityIdentifier sid, PipeAccessRights rights) => dacl.Cast<GenericAce>().Any(ace =>
            ace is CommonAce { AceType: AceType.AccessAllowed, AceFlags: AceFlags.None } allow &&
            allow.SecurityIdentifier == sid && allow.AccessMask == (int)rights);
        return Grants(owner, PipeAccessRights.FullControl) && Grants(logon, ClientRights);
    }

    internal readonly record struct ConsoleToken(int OpenError, SecurityIdentifier? User = null, int Elevation = 0);

    internal static bool ConsoleProcessMatches(string? image, SecurityIdentifier user, Func<ConsoleToken> readToken)
    {
        if (!ConsolePeer(false).Equals(image, StringComparison.OrdinalIgnoreCase)) return false;
        var token = readToken();
        // Only OpenProcessToken itself may be denied across IL. A readable token must pass both checks.
        const int accessDenied = 5;
        return token.OpenError == accessDenied ||
            (token.OpenError == 0 && token.Elevation == 1 && token.User == user);
    }

    private static ConsoleToken ReadConsoleToken(SafeProcessHandle process)
    {
        const uint tokenQuery = 8;
        if (!OpenProcessToken(process, tokenQuery, out var token)) return new(Marshal.GetLastPInvokeError());
        using (token)
        {
            if (!GetTokenInformation(token, 20, out int elevated, sizeof(int), out _) || elevated != 1)
                return default;
            const int tokenUser = 1;
            GetTokenInformation(token, tokenUser, 0, 0, out int length);
            if (length <= 0) return default;
            var buffer = Marshal.AllocHGlobal(length);
            try
            {
                return GetTokenInformation(token, tokenUser, buffer, length, out _)
                    ? new(0, new SecurityIdentifier(Marshal.ReadIntPtr(buffer)), elevated)
                    : default;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }

    // The development pair is either co-deployed or in matching solution build directories.
    internal static string ConsolePeer(bool host)
    {
        string name = host ? "UniHub.Host" : "UniHub.Daemon";
        string local = Path.Combine(AppContext.BaseDirectory, name + ".exe");
        if (File.Exists(local)) return local;
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var config = host ? output.Parent : output.Parent?.Parent;
        if (config?.Parent?.Parent?.Parent is not { } src ||
            !config.Parent.Name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            !config.Parent.Parent.Name.Equals(host ? "UniHub.Daemon" : "UniHub.Host", StringComparison.OrdinalIgnoreCase) ||
            !src.Name.Equals("src", StringComparison.OrdinalIgnoreCase)) return local;
        string target = host ? "net10.0-windows10.0.26100.0/win-x64" : "net10.0-windows";
        return Path.GetFullPath(Path.Combine(src.FullName, name, "bin", config.Name, target, name + ".exe"));
    }

    internal static bool Matches(NamedPipeServerStream pipe, int sessionId, string expectedImage)
    {
        if (!GetNamedPipeClientSessionId(pipe.SafePipeHandle, out int session) || session != sessionId ||
            !GetNamedPipeClientProcessId(pipe.SafePipeHandle, out int pid)) return false;
        const uint queryLimitedInformation = 0x1000;
        using var process = OpenProcess(queryLimitedInformation, false, pid);
        const uint tokenQuery = 8;
        const int tokenElevation = 20;
        if (process.IsInvalid || !OpenProcessToken(process, tokenQuery, out var token)) return false;
        using (token)
            return GetTokenInformation(token, tokenElevation, out int elevated, sizeof(int), out _) &&
                elevated == 0 && expectedImage.Equals(ImagePath(process), StringComparison.OrdinalIgnoreCase);
    }

    private static string? ImagePath(SafeProcessHandle process)
    {
        int length = 32768;
        var path = new char[length];
        return QueryFullProcessImageNameW(process, 0, path, ref length)
            ? new string(path, 0, length) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        internal int Length;
        internal nint Descriptor;
        internal int Inherit;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipeW(string name, uint openMode, uint mode,
        int instances, int output, int input, int timeout, ref SecurityAttributes security);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind,
        nint info, int size, out int length);

    [DllImport("advapi32.dll")]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind,
        out int elevation, int size, out int length);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out int id);

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out int id);

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int id);

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, int flags,
        [Out] char[] path, ref int size);
}
