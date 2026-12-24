using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace UniHub.Adapter.WindowsAudio;

[SupportedOSPlatform("windows")]
public sealed class Probe
{
    private static readonly PropertyKey FriendlyName = new(new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    private static IMMDeviceEnumerator Open() => (IMMDeviceEnumerator)Activator.CreateInstance(
        Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!)!;

    private static string? Default(IMMDeviceEnumerator devices, Flow flow, Role role)
    {
        int hr = devices.GetDefaultAudioEndpoint(flow, role, out var device);
        if (hr == unchecked((int)0x80070490)) return null; // No endpoint for this role.
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            device.GetId(out string id);
            return id;
        }
        finally { Marshal.ReleaseComObject(device); }
    }

    private static string Label(IMMDevice device)
    {
        device.OpenPropertyStore(0, out var store);
        try
        {
            store.GetValue(FriendlyName, out var value);
            try { return value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) ?? "" : ""; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    private static void WithVolume(IMMDevice device, Action<IAudioEndpointVolume> action)
    {
        device.Activate(typeof(IAudioEndpointVolume).GUID, 23, 0, out object volume);
        try { action((IAudioEndpointVolume)volume); }
        finally { Marshal.ReleaseComObject(volume); }
    }

    public IReadOnlyList<AudioPort> Enumerate()
    {
        var result = new List<AudioPort>();
        var devices = Open();
        try
        {
            foreach (var flow in Enum.GetValues<Flow>())
            {
                var console = Default(devices, flow, Role.Console);
                var multimedia = Default(devices, flow, Role.Multimedia);
                var communications = Default(devices, flow, Role.Communications);
                devices.EnumAudioEndpoints(flow, 1, out var collection); // DEVICE_STATE_ACTIVE
                try
                {
                    collection.GetCount(out uint count);
                    for (uint index = 0; index < count; index++)
                    {
                        collection.Item(index, out var device);
                        try
                        {
                            device.GetId(out string id);
                            string label = Label(device);
                            WithVolume(device, v =>
                            {
                                v.GetMasterVolumeLevelScalar(out float scalar);
                                v.GetMute(out bool mute);
                                uint hardware = 0;
                                if (flow == Flow.Capture && label.Contains("INZONE H9 II", StringComparison.OrdinalIgnoreCase))
                                    v.QueryHardwareSupport(out hardware);
                                result.Add(new(id, label, flow, (int)Math.Round(scalar * 100), mute,
                                    id == console, id == multimedia, id == communications) { HardwareVolume = (hardware & 1) != 0, HardwareMute = (hardware & 2) != 0 });
                            });
                        }
                        catch (COMException ex) when (ex.HResult == unchecked((int)0x88890004))
                        {
                            // AUDCLNT_E_DEVICE_INVALIDATED: unplugged during enumeration.
                        }
                        finally { Marshal.ReleaseComObject(device); }
                    }
                }
                finally { Marshal.ReleaseComObject(collection); }
            }
        }
        finally { Marshal.ReleaseComObject(devices); }
        return result;
    }

    internal sealed class Session : IAudioSession
    {
        public IReadOnlyList<AudioPort> Enumerate() => new Probe().Enumerate();
        public void SetVolume(string id, int percent) =>
            Change(id, v => v.SetMasterVolumeLevelScalar(percent / 100f, 0));
        public void SetMute(string id, bool muted) => Change(id, v => v.SetMute(muted, 0));

        private static void Change(string id, Action<IAudioEndpointVolume> action)
        {
            var devices = Open();
            try
            {
                devices.GetDevice(id, out var device);
                try { WithVolume(device, action); }
                finally { Marshal.ReleaseComObject(device); }
            }
            finally { Marshal.ReleaseComObject(devices); }
        }
    }
}
