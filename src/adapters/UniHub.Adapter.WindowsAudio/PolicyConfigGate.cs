using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using UniHub.Shared;

[assembly: InternalsVisibleTo("UniHub.Adapter.Session.Tests")]

namespace UniHub.Adapter.WindowsAudio;

// This ABI is private. Only probe on opt-in and inside the supported Windows range.
public sealed class PolicyConfigGate
{
    private readonly Version version;
    private readonly Func<int> query;
    private readonly Func<string, Role, int> change;
    private bool enabled;
    public int? ProbeHResult { get; private set; }
    public int? SwitchHResult { get; private set; }

    [SupportedOSPlatform("windows")]
    public PolicyConfigGate() : this(Environment.OSVersion.Version, QueryPolicy, ChangeDefault) { UsesSystemPolicy = true; }
    internal bool UsesSystemPolicy { get; }

    internal PolicyConfigGate(Version version, Func<int> query, Func<string, Role, int> change)
    {
        this.version = version;
        this.query = query;
        this.change = change;
    }

    public bool Enabled
    {
        get => enabled;
        set
        {
            enabled = false;
            if (!value || version is not { Major: 10, Minor: 0, Build: >= 22000 and <= 26999 }) return;
            try { ProbeHResult = query(); }
            catch (Exception e) when (IsPolicyFailure(e)) { ProbeHResult = e.HResult; }
            enabled = ProbeHResult == 0;
        }
    }

    internal Outcome Switch(string id, Role role)
    {
        if (!Enabled) return Outcome.PolicyDisabled;
        try { SwitchHResult = change(id, role); }
        catch (Exception e) when (IsPolicyFailure(e)) { SwitchHResult = e.HResult; }
        if (SwitchHResult >= 0) return Outcome.Applied;
        enabled = false;
        return Outcome.PolicyDisabled;
    }

    private static bool IsPolicyFailure(Exception e) =>
        e is COMException or InvalidCastException or UnauthorizedAccessException or TypeLoadException;

    [SupportedOSPlatform("windows")]
    private static int QueryPolicy() => WithClient(instance =>
    {
        var iid = typeof(IPolicyConfig).GUID;
        var unknown = Marshal.GetIUnknownForObject(instance);
        try
        {
            int hr = Marshal.QueryInterface(unknown, in iid, out var policy);
            if (policy != 0) Marshal.Release(policy);
            else if (hr == 0) return unchecked((int)0x80004002); // E_NOINTERFACE
            return hr;
        }
        finally { Marshal.Release(unknown); }
    });

    [SupportedOSPlatform("windows")]
    private static int ChangeDefault(string id, Role role) =>
        WithClient(instance => ((IPolicyConfig)instance).SetDefaultEndpoint(id, role));

    [SupportedOSPlatform("windows")]
    private static int WithClient(Func<object, int> operation)
    {
        var type = Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"), true)!;
        var instance = Activator.CreateInstance(type)!;
        try { return operation(instance); }
        finally { Marshal.ReleaseComObject(instance); }
    }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void GetMixFormat();
        void GetDeviceFormat();
        void ResetDeviceFormat();
        void SetDeviceFormat();
        void GetProcessingPeriod();
        void SetProcessingPeriod();
        void GetShareMode();
        void SetShareMode();
        void GetPropertyValue();
        void SetPropertyValue();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, Role role);
    }
}
