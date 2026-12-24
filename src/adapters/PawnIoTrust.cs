using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;

namespace UniHub.DriverTrust;

// Shared source, compiled into each consumer. No dependency between optional adapters.
internal static class PawnIoTrust
{
    private const string Publisher = "Microsoft Windows Hardware Compatibility Publisher";
    // Avoid a network revocation check while returning fans to automatic control.
    // Trust is scoped to bytes verified in this process. A replacement must pass WinTrust again.
    private static volatile string? verifiedDigest;
    private static readonly Version Minimum = new(2, 2, 0);

    internal static bool Accept(bool trusted, bool microsoftRoot, string publisher, Version file, Version product) =>
        trusted && microsoftRoot && publisher == Publisher && file >= Minimum && product >= Minimum;

    internal static FileStream Open()
    {
        const string prefix = @"\SystemRoot\System32\DriverStore\FileRepository\pawnio.inf_amd64_";
        if (!OperatingSystem.IsWindows() || Microsoft.Win32.Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\PawnIO", "ImagePath", null) is not string image ||
            !image.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !image.EndsWith(@"\PawnIO.sys", StringComparison.OrdinalIgnoreCase) ||
            image.Length <= prefix.Length + 11 || !image[prefix.Length..^11].All(char.IsAsciiHexDigit))
            throw new IOException("Unknown PawnIO driver path");
        var path = Path.Combine(Environment.SystemDirectory, image[@"\SystemRoot\System32\".Length..]);
        var file = File.OpenRead(path);
        try
        {
            var digest = Convert.ToHexString(SHA256.HashData(file));
            file.Position = 0;
            if (verifiedDigest == digest) return file;
            var version = FileVersionInfo.GetVersionInfo(path);
            if (!Verify(path, file, new(version.FileMajorPart, version.FileMinorPart, version.FileBuildPart),
                    new(version.ProductMajorPart, version.ProductMinorPart, version.ProductBuildPart)))
                throw new IOException("PawnIO requires Microsoft WHCP Authenticode and version >= 2.2.0");
            verifiedDigest = digest;
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private static bool Verify(string path, FileStream file, Version version, Version product)
    {
        var handle = file.SafeFileHandle.DangerousGetHandle();
        try
        {
            // Driver packages can carry a vendor signature on the PE and WHCP on the catalog.
            // Verify this open file as a catalog member, never just the signature on the .cat.
            var catalog = Path.ChangeExtension(path, ".cat");
            if (File.Exists(catalog) && CryptCATAdminAcquireContext2(out var admin, 0, "SHA256", 0, 0))
            {
                try
                {
                    byte[] hash = new byte[32];
                    int length = hash.Length;
                    if (CryptCATAdminCalcHashFromFileHandle2(admin, handle, ref length, hash, 0) && length == hash.Length)
                    {
                        file.Position = 0;
                        var member = new CatalogInfo
                        {
                            Size = Marshal.SizeOf<CatalogInfo>(), Catalog = catalog, Tag = Convert.ToHexString(hash),
                            Path = path, Handle = handle, Admin = admin
                        };
                        if (VerifySigner(member, 2, version, product)) return true;
                    }
                }
                finally { CryptCATAdminReleaseContext(admin, 0); }
            }
            file.Position = 0;
            return VerifySigner(new FileInfoNative { Size = Marshal.SizeOf<FileInfoNative>(), Path = path,
                Handle = handle }, 1, version, product);
        }
        finally { GC.KeepAlive(file); }
    }

    private static bool VerifySigner<T>(T info, int choice, Version version, Version product) where T : struct
    {
        Guid action = new("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var data = new TrustData
        {
            Size = Marshal.SizeOf<TrustData>(), Ui = 2, Choice = choice, StateAction = 1,
            Flags = 0x80, // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
            File = Marshal.AllocHGlobal(Marshal.SizeOf<T>())
        };
        bool initialized = false;
        try
        {
            Marshal.StructureToPtr(info, data.File, false);
            initialized = true;
            if (WinVerifyTrust(-1, ref action, ref data) != 0 || data.State == 0) return false;
            var provider = WTHelperProvDataFromStateData(data.State);
            if (provider == 0) return false;
            var signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            if (signer == 0) return false;
            var chain = Marshal.PtrToStructure<Signer>(signer);
            if (chain.Error != 0 || chain.Context == 0 || chain.Count == 0 || chain.Certs == 0) return false;
            var cert = Marshal.ReadIntPtr(chain.Certs, IntPtr.Size); // CRYPT_PROVIDER_CERT.pCert
            if (cert == 0) return false;
            var policy = new Policy { Size = Marshal.SizeOf<Policy>() };
            var status = new PolicyStatus { Size = Marshal.SizeOf<PolicyStatus>() };
            bool root = CertVerifyCertificateChainPolicy(7, chain.Context, ref policy, ref status) && status.Error == 0;
            var name = new StringBuilder(256);
            if (CertGetNameStringW(cert, 4, 0, 0, name, name.Capacity) <= 1) return false;
            return Accept(true, root, name.ToString(), version, product);
        }
        finally
        {
            if (data.State != 0)
            {
                data.StateAction = 2;
                WinVerifyTrust(-1, ref action, ref data);
            }
            if (initialized) Marshal.DestroyStructure<T>(data.File);
            Marshal.FreeHGlobal(data.File);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoNative { public int Size; public string Path; public nint Handle, KnownSubject; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CatalogInfo
    {
        public int Size, Version;
        public string Catalog, Tag, Path;
        public nint Handle, Hash;
        public int HashLength;
        public nint Context, Admin;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public int Size;
        public nint PolicyData, ClientData;
        public int Ui, Revocation, Choice;
        public nint File;
        public int StateAction;
        public nint State, Url;
        public int Flags, Context;
        public nint Settings;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Signer
    {
        public int Size, TimeLow, TimeHigh, Count;
        public nint Certs;
        public int Type;
        public nint Info;
        public int Error, CounterCount;
        public nint Counters, Context;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Policy { public int Size, Flags; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)]
    private struct PolicyStatus { public int Size, Error, Chain, Element; public nint Extra; }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CryptCATAdminAcquireContext2(out nint admin, nint subsystem, string algorithm, nint policy, int flags);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern bool CryptCATAdminCalcHashFromFileHandle2(nint admin, nint file, ref int size, [Out] byte[] hash, int flags);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern bool CryptCATAdminReleaseContext(nint admin, int flags);
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll")] private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll")] private static extern nint WTHelperGetProvSignerFromChain(nint provider, int i, bool counter, int j);
    [DllImport("crypt32.dll")] private static extern bool CertVerifyCertificateChainPolicy(nint policy, nint context,
        ref Policy parameters, ref PolicyStatus status);
    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CertGetNameStringW(nint cert, int type, int flags, nint param, StringBuilder name, int length);
}
