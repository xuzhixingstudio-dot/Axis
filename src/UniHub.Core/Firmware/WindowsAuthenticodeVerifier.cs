using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace UniHub.Core.Firmware;

public interface IFirmwareSignatureVerifier
{
    // Return only the leaf of the signature which actually passed trust validation.
    X500DistinguishedName? Verify(string path);
}

public sealed class WindowsAuthenticodeVerifier : IFirmwareSignatureVerifier
{
    internal static string? MatchPublisher(X500DistinguishedName? subject, IReadOnlyList<string> expected)
    {
        if (subject == null) return null;
        foreach (var rdn in subject.EnumerateRelativeDistinguishedNames())
        {
            if (rdn.HasMultipleElements || rdn.GetSingleElementType().Value is not ("2.5.4.3" or "2.5.4.10")) continue;
            var value = rdn.GetSingleElementValue();
            if (value != null && expected.Contains(value, StringComparer.OrdinalIgnoreCase)) return value;
        }
        return null;
    }

    public X500DistinguishedName? Verify(string path)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var file = new TrustFile
        {
            Size = Marshal.SizeOf<TrustFile>(), Path = Marshal.StringToCoTaskMemUni(path),
            Handle = handle.DangerousGetHandle()
        };
        var data = new TrustData
        {
            Size = Marshal.SizeOf<TrustData>(), Ui = 2, Choice = 1, StateAction = 1, // NONE, FILE, VERIFY
            // WinVerifyTrust owns timestamp and chain validity. Never limit a timestamped
            // signature to the leaf's lifetime or rebuild its chain at the current time.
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
            if (chain.Error != 0 || chain.Count <= 0 || chain.Certs == 0 || chain.Context == 0) return null;
            var leaf = Marshal.ReadIntPtr(chain.Certs, IntPtr.Size); // CRYPT_PROVIDER_CERT.pCert
            if (leaf == 0) return null;
            var cert = Marshal.PtrToStructure<CertContext>(leaf);
            if (cert.Bytes == 0 || cert.Size is <= 0 or > 1048576) return null;
            var der = new byte[cert.Size];
            Marshal.Copy(cert.Bytes, der, 0, der.Length);
            using var verified = X509CertificateLoader.LoadCertificate(der);
            return verified.SubjectName;
        }
        catch (CryptographicException) { return null; }
        finally
        {
            if (data.State != 0)
            {
                data.StateAction = 2; // WTD_STATEACTION_CLOSE
                WinVerifyTrust(-1, ref action, ref data);
            }
            Marshal.FreeHGlobal(data.File);
            Marshal.FreeCoTaskMem(file.Path);
            GC.KeepAlive(handle);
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
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct CertContext { public int Encoding; public nint Bytes; public int Size; }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(nint hwnd, ref Guid action, ref TrustData data);
    [DllImport("wintrust.dll")] private static extern nint WTHelperProvDataFromStateData(nint state);
    [DllImport("wintrust.dll")] private static extern nint WTHelperGetProvSignerFromChain(nint provider, int index, bool counter, int counterIndex);
}
