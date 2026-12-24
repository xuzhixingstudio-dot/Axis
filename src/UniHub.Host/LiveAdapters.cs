using System.Collections.Immutable;
using UniHub.Ipc;
using static UniHub.Host.HardwareReads;
using UniHub.Shared;
using Board = UniHub.Adapter.PlatformSensors;
using Audio = UniHub.Adapter.WindowsAudio;
using Display = UniHub.Adapter.WindowsDisplay;
using Platform = UniHub.Adapter.WindowsPlatform;

namespace UniHub.Host;

internal static partial class LiveAdapters
{
    // Called only after the hardware lease has been acquired.
    static partial void AddPeripheralSource(ref IReadOnlyPeripheralSource? source);
    static partial void AddGpuSource(ref IReadOnlyGpuSource? source);
    static partial void AddBoardSource(ref Func<Device[]> source);

    public static LiveControlledHubClient CreateControlled(string? wakeMac, IReadbackLockStore? persistence, string? tvAddress, DesktopSession desktop, DeckListener deck, ProtocolDiagnostics protocols)
    {
        IReadOnlyPeripheralSource? peripherals = null;
        IReadOnlyGpuSource? gpu = null;
        Func<Device[]> board = Motherboard;
        AddPeripheralSource(ref peripherals);
        AddGpuSource(ref gpu);
        AddBoardSource(ref board);
        var audio = new Audio.Driver
        {
            MonitorEndpoints = (Environment.GetEnvironmentVariable("UNIHUB_MONITOR_ENDPOINTS") ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToImmutableHashSet()
        };
        var readbacks = new Dictionary<string, Func<Device, Patch, Device>>();
        var profiles = new GameAudioBinding(audio);
        var ddc = new Display.M10sDdc();
        var tv = new Television(tvAddress);
        Platform.PlatformControl PlatformSettings() => new(wakeMac ?? tv.Mac);
        var platform = PlatformSettings();
        DisplayDdc Read(string id)
        {
            var data = ddc.Read(id, out var reasons);
            return data with { Diagnostics = [.. reasons] };
        }
        DisplayDdc Refresh(string id, DisplayGroup? group) => group switch
        {
            null => ddc.ReadFull(id),
            DisplayGroup.Picture => ddc.ReadGroup(id, Display.M10sGroup.Picture),
            DisplayGroup.Color => ddc.ReadGroup(id, Display.M10sGroup.Color),
            DisplayGroup.Gaming => ddc.ReadGroup(id, Display.M10sGroup.Gaming),
            DisplayGroup.Display => ddc.ReadGroup(id, Display.M10sGroup.Display),
            _ => throw new ArgumentOutOfRangeException(nameof(group))
        };
        return new(new(() => ProtectOutputs(audio.ReadSession()), audio.ApplySession, Read, ddc.Apply, new AgentDisplayPreview(new Display.DisplayPreview()),
                platform.ReadPower, platform.SetPower, () => PlatformSettings().ReadNetwork(), () => PlatformSettings().Wake())
            {
                ReadGameAudio = profiles.Read, ApplyGameAudio = profiles.Apply,
                SizePreview = id => new Display.M10sSizePreview(id),
                SetAudioPolicy = enabled => audio.Policy.Enabled = enabled,
                RefreshDdc = Refresh, RecheckDdc = ddc.Recheck, RestoreRgbDefaults = ddc.RestoreRgbDefaults,
                Peripherals = [PeripheralReads.PointerBinding(readbacks, () => SessionAgent.LocalSession.Unlocked() &&
                    FullscreenHudWatcher.ForegroundCoversMonitor() &&
                    (desktop.AgentGame == true || desktop.ForegroundScene() is "competitive" or "performance")),
                    deck.Binding(), PeripheralReads.KeyboardBinding(readbacks),
                    HeadsetBinding(readbacks), BoardLighting.Create(readbacks), tv.Binding(readbacks)]
            }, persistence, [
            new("NVML", Graphics, Optional: true), new("USB", () => DeskCards.Screens(Adapter.LiveScreenGuard.DeskProbe.Scan()), TimeSpan.FromSeconds(6), Optional: true),
            new("HID", protocols.ReadCards, TimeSpan.FromSeconds(5), Optional: true),
            new("Gamepad", () => DeskCards.Controller(Adapter.GamepadHid.Probe.Enumerate()), TimeSpan.FromSeconds(3), Optional: true),
            new("CIM", board, TimeSpan.FromSeconds(30))], new ReadOnlySources(peripherals, gpu))
        { DiscoverLamps = PeripheralReads.Lamps, VerifiedReadbacks = readbacks };
    }

    private static Transport.LivePeripheral HeadsetBinding(Dictionary<string, Func<Device, Patch, Device>> readbacks)
    {
        var driver = new Adapter.HeadsetHid.Driver();
        Device Actual(bool found)
        {
            var device = HeadsetDevice(found, driver.Status, driver.Access, driver.SidetoneAccess, driver.Health, driver.BalanceAccess, driver.TimerAccess);
            if (driver.Ambient is not { } ambient) return device;
            var value = new AmbientSound(ambient.Level, ambient.VoiceFocus);
            return device with { Capabilities = device.Capabilities.SetItem(value.Id, new(value, driver.AmbientAccess, driver.Health)) };
        }
        readbacks["headset"] = (prior, _) => driver.Status == null ? Read(prior) : Actual(true);
        Device Read(Device? prior)
        {
            driver.Resume();
            try
            {
                bool found = driver.Pull(includeTimer: true).Count != 0;
                return Actual(found);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
            { return HeadsetDevice(Adapter.HeadsetHid.Probe.Inventory().Any(Adapter.HeadsetHid.Probe.Matches), null, Access.Read, Access.Read, driver.Health); }
        }
        return new("headset", "sony", Read, patch => patch switch
        {
            SetAmbientSound s => driver.SetAmbient(s.Level, s.VoiceFocus),
            SetAnc mode => driver.Write(mode),
            SetBalance balance => driver.SetBalance(balance.GameChat),
            SetAutoPowerOff timer => driver.SetAutoPowerOff(timer.Minutes),
            SetSidetone tone => driver.SetSidetone(tone.Level),
            _ => Outcome.Invalid
        }, driver.Release, driver.Dispose) { Recheck = _ => !driver.Locked || driver.Revalidate() };
    }

    private static Device[] Motherboard()
    {
        var sample = Board.Probe.Capture();
        var board = sample.Board ?? "主板型号不可用";
        var cpu = sample.Cpu ?? "处理器型号不可用";
        var vendor = string.Equals(sample.Manufacturer, "Micro-Star International Co., Ltd.", StringComparison.OrdinalIgnoreCase)
            ? "msi" : sample.Manufacturer ?? "cim";
        var model = vendor == "msi" ? $"MSI {board.Split(" (")[0]}" : board;
        return [Device("board", vendor, DeviceCategory.System, cpu, model, Board.Codec.Decode(sample))];
    }
}
