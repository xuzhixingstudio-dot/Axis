using System.Collections.Immutable;
using Microsoft.Extensions.Time.Testing;
using UniHub.Adapter.WindowsDisplay;
using UniHub.Shared;
using UniHub.Transport;
using Audio = UniHub.Adapter.WindowsAudio;
using Power = UniHub.Adapter.WindowsPlatform;

namespace UniHub.Ipc.Tests;

// Every OS-facing operation, including reads, uses memory owned by this test instance.
internal sealed class LiveControlRig : Audio.IAudioSession, IDisposable
{
    public readonly FakeTimeProvider Clock = new();
    public Audio.AudioPort Port = new("speaker", "Genelec 9320", Audio.Flow.Playback, 90, false, true, true, false);
    public readonly List<string> Calls = [];
    public readonly List<byte[]> Packets = [];
    public bool IgnoreAudio, IgnorePower, IgnoreDisplay, FailRestore;
    public bool ThrowVcp;
    public int VcpOffset;
    public string Model = "SDM27Q102*30";
    public bool Clone;
    public readonly Dictionary<byte, int> Values = new() { [16] = 50, [18] = 75, [96] = 15, [98] = 25, [214] = 1 };
    public Power.PowerScheme Scheme = Power.Codec.Scheme(new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"), "Balanced");
    public Layout Current = new("oled", ImmutableDictionary<string, ScreenState>.Empty
        .Add("oled", new(true, false)).Add("tv", new(false, false)));
    public readonly LiveControlledHubClient Client;
    public readonly Dictionary<string, Func<Device, Patch, Device>> Readbacks = [];

    public IReadOnlyList<Audio.AudioPort> Enumerate() => [Port];
    public void SetVolume(string id, int percent)
    {
        Calls.Add($"volume={percent}");
        if (!IgnoreAudio) Port = Port with { Volume = percent };
    }

    public void SetMute(string id, bool muted)
    {
        Calls.Add($"mute={muted}");
        if (!IgnoreAudio) Port = Port with { Muted = muted };
    }

    private Output[] Outputs()
    {
        var oled = new Output("oled", Model, "source", Current.Screens["oled"].Enabled, false, 2560, 1440,
            Current.Primary == "oled" ? 0 : 1920, 0, 480, true, Current.Screens["oled"].Hdr);
        return [oled, oled with { Id = "tv", Model = "TV", Source = Clone ? "source" : "hdmi",
            Active = Clone || Current.Screens["tv"].Enabled, X = Current.Primary == "tv" ? 0 : 2560,
            HdrEnabled = Current.Screens["tv"].Hdr }];
    }

    public LiveControlRig(string? mac = "02:AB:CD:EF:12:34", IReadbackLockStore? persistence = null, bool sessionMode = false,
        LivePeripheral[]? bindings = null, Func<LiveControls, LiveControls>? configure = null, params Device[] additional)
    {
        var audio = new Audio.Driver(this, new Audio.PolicyConfigGate());
        var platform = new Power.PlatformControl(mac, () => Scheme, id =>
        {
            Calls.Add("power");
            if (!IgnorePower) Scheme = Power.Codec.Scheme(id, "plan");
        }, () => [], Packets.Add);
        var ddc = new M10sDdc(Outputs, _ => Values.Select(p => new Reading(p.Key, p.Value, 100)).ToArray(),
            (id, code, value) =>
            {
                Calls.Add($"{id}/{code}={value}");
                if (ThrowVcp) throw new IOException();
                Values[code] = value + VcpOffset;
                return new(code, Values[code], 100);
            });
        var display = new DisplayPreview(() => Codec.Topology(Outputs()), next =>
        {
            Calls.Add("display");
            if (!IgnoreDisplay) Current = next;
        }, () =>
        {
            var original = Current;
            return () =>
            {
                Calls.Add("restore");
                if (FailRestore) throw new IOException();
                Current = original;
            };
        }, Clock);
        var controls = new LiveControls(sessionMode ? audio.ReadSession : audio.Read,
            sessionMode ? audio.ApplySession : patch => audio.Apply(patch), ddc.Read, ddc.Apply, display,
            platform.ReadPower, platform.SetPower, platform.ReadNetwork, platform.Wake) { RecheckDdc = ddc.Recheck, RestoreRgbDefaults = ddc.RestoreRgbDefaults, Peripherals = bindings ?? [] };
        var gpu = new GpuPowerLimit(400, new(0, 600, 1));
        Client = new(configure?.Invoke(controls) ?? controls, persistence, new LiveSource("telemetry", () =>
        [
            .. additional,
            new("gpu", "nvidia", DeviceCategory.Gpu, "GPU", "5090 D", ImmutableDictionary<CapabilityId, Slot>.Empty
                .Add(gpu.Id, new(gpu, Access.Read, Tier: 2))),
            new("pointer", "razer", DeviceCategory.Pointer, "Mouse", "Viper", ImmutableDictionary<CapabilityId, Slot>.Empty)
        ])) { VerifiedReadbacks = Readbacks };
    }

    public ValueTask<HubSnapshot> Pull() => Client.PullAsync();
    public ValueTask<Reply> Send(HubCommand command) => Client.ExecuteAsync(command);
    public ValueTask<Reply> Put(string id, Patch patch) => Send(new Write(id, patch));
    public void Dispose() => Client.Dispose();
}
