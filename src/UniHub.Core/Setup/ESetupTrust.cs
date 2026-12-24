using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace UniHub.Core.Setup;

// Approve a new build by reviewing the release, the exact signed bytes and the
// signing certificate together. No update data comes from the caller or disk.
internal sealed record SetupRelease(Version Version, int Size, string Digest, string Certificate)
{
    internal const string FileName = "PawnIO_setup.exe";
    internal const string Publisher = "namazso.eu";
    internal static readonly Version Minimum = new(2, 2, 0);
    internal static readonly SetupRelease Current = new(new(2, 2, 0), 3410960,
        "1f519a22e47187f70a1379a48ca604981c4fcf694f4e65b734aaa74a9fba3032",
        "8166CB6A0B4D058ECF5E499193E3EE74F1DA7B3AAA6FDE89CA2111E61F0AF792");
    private static readonly Version[] Revoked = [];
    internal string Url => $"https://github.com/namazso/PawnIO.Setup/releases/download/{Version}/{FileName}";
    internal bool Approved => this == Current && IsSupported(Version);
    internal static bool IsSupported(Version version) => AcceptVersion(version, Revoked);
    internal static bool AcceptVersion(Version version, IEnumerable<Version> revoked) =>
        version >= Minimum && !revoked.Contains(version);

    internal bool Matches(Stream input) => Approved && input.Length == Size &&
        Convert.ToHexString(SHA256.HashData(input)).Equals(Digest, StringComparison.OrdinalIgnoreCase);

    internal X500DistinguishedName? Verify(FileStream file)
    {
        if (!OperatingSystem.IsWindows() || !Matches(file)) return null;
        file.Position = 0;
        return VerifyEmbedded(file);
    }

    // Bind the certificate pin and timestamp to the provider's actual trusted
    // signer. Never infer the signer from the first certificate in the PE.
    private X500DistinguishedName? VerifyEmbedded(FileStream input)
    {
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var file = new TrustFile
        {
            Size = Marshal.SizeOf<TrustFile>(), Path = Marshal.StringToCoTaskMemUni(input.Name),
            Handle = input.SafeFileHandle.DangerousGetHandle()
        };
        var data = new TrustData
        {
            Size = Marshal.SizeOf<TrustData>(), Ui = 2, Choice = 1, StateAction = 1,
            Revocation = 1, Flags = 0x80, // WTD_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT
            File = Marshal.AllocHGlobal(file.Size)
        };
        try
        {
            Marshal.StructureToPtr(file, data.File, false);
            if (WinVerifyTrust(-1, ref action, ref data) != 0 || data.State == 0) return null;
            var provider = WTHelperProvDataFromStateData(data.State);
            if (provider == 0) return null;
            var signer = WTHelperGetProvSignerFromChain(provider, 0, false, 0);
            if (signer == 0) return null;
            var chain = Marshal.PtrToStructure<Signer>(signer);
            if (!chain.Valid || chain.CounterCount < 1 || chain.Counters == 0) return null;
            var timestamp = WTHelperGetProvSignerFromChain(provider, 0, true, 0);
            if (timestamp == 0 || !Marshal.PtrToStructure<Signer>(timestamp).Valid) return null;
            var leaf = Marshal.ReadIntPtr(chain.Certs, IntPtr.Size);
            if (leaf == 0) return null;
            var cert = Marshal.PtrToStructure<CertContext>(leaf);
            if (cert.Bytes == 0 || cert.Size is <= 0 or > 1048576) return null;
            var der = new byte[cert.Size];
            Marshal.Copy(cert.Bytes, der, 0, der.Length);
            if (Convert.ToHexString(SHA256.HashData(der)) != Certificate) return null;
            using var verified = X509CertificateLoader.LoadCertificate(der);
            return verified.SubjectName;
        }
        finally
        {
            if (data.State != 0)
            {
                data.StateAction = 2;
                WinVerifyTrust(-1, ref action, ref data);
            }
            Marshal.FreeHGlobal(data.File);
            Marshal.FreeCoTaskMem(file.Path);
            GC.KeepAlive(input);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile { public int Size; public nint Path, Handle, KnownSubject; }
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
        public readonly bool Valid => Error == 0 && Count > 0 && Certs != 0 && Context != 0;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct CertContext { public int Encoding; public nint Bytes; public int Size; }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll")] private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll")] private static extern nint WTHelperGetProvSignerFromChain(nint provider, int index, bool counter, int counterIndex);
}
