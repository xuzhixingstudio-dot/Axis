using System.Collections.Immutable;
using UniHub.Adapter.MagneticKeyboard;
using UniHub.Transport;
using UniHub.Shared;
using Kb = UniHub.Adapter.MagneticKeyboard.Probe;
using static UniHub.Host.HardwareReads;

namespace UniHub.Host;

internal static partial class PeripheralReads
{
    internal static LivePeripheral KeyboardBinding(Dictionary<string, Func<Device, Patch, Device>> readbacks)
    {
        Driver? driver = null;
        FalchionStatus? cached = null;
        FalchionConfiguration? detail = null;
        long refreshAt = 0;
        int? color = null;
        int colorReads = 0;
        Adapter.MagneticKeyboard.Endpoint[] endpoints = [];
        readbacks["he"] = (prior, _) => cached == null ? Read(prior) : Project();
        Device Read(Device? prior)
        {
            endpoints = Kb.Enumerate();
            var control = endpoints.Where(Kb.ControlCandidate).ToArray();
            if (control.Length != 1) { driver?.Release(); driver = null; cached = null; detail = null; color = null; colorReads = 0; }
            else
            {
                var e = control[0];
                if (cached == null || Environment.TickCount64 >= refreshAt ||
                    Kb.ReadProfile() != (cached.Count, cached.Current))
                {
                    driver ??= new Driver(new(e.Vid, e.Pid, (byte)e.Interface, e.Page, e.Usage));
                    cached = driver.ReadLive();
                    // The finish never changes. Two attempts per connection, after the settings are in.
                    if (cached != null && color == null && colorReads++ < 2) color = driver.ReadColorId();
                    refreshAt = Environment.TickCount64 + 15000;
                }
            }
            return Project();
        }
        Device Project()
        {
            var device = Keyboard(endpoints, cached, driver, color);
            if (cached == null || cached.Current != detail?.Status.Current || cached.Effect != detail.Status.Effect)
                detail = null;
            if (cached == null || driver == null) return device;
            var matrix = Matrix(cached, detail);
            return device with { Capabilities = device.Capabilities.SetItem(matrix.Id, new(matrix, driver.ActuationAccess)) };
        }
        Outcome ApplyBatch(ApplyKeyBatch batch, CancellationToken cancellationToken)
        {
            if (driver == null || cached == null || detail == null) return Outcome.Locked;
            var result = ApplyKeys(driver, detail, batch, cancellationToken);
            detail = result.Actual ?? (result.Outcome is Outcome.ReadbackMismatch or Outcome.Disconnected ? null : detail);
            cached = detail?.Status;
            return result.Outcome;
        }
        Outcome Apply(Patch patch)
        {
            if (driver == null || cached == null) return Outcome.Locked;
            if (patch is RefreshKeyboardMatrix)
            {
                detail = driver.ReadConfiguration();
                if (detail == null) return Outcome.Locked;
                cached = detail.Status;
                return Outcome.Applied;
            }
            if (patch is SetKeyActuation or SetKeyDeadzone or SetKeyRapidTrigger or SetKeyBinding or SetGlobalDeadzone)
                return ApplyBatch(new(cached.Current, [(MatrixEdit)patch]), default);
            if (patch is MatrixEdit edit)
            {
                if (detail == null) return Outcome.Locked;
                if (Translate(edit, detail) is not { } change) return Outcome.Invalid;
                var result = driver.ApplyConfiguration(detail, change, edit.Confirmed);
                detail = result.Actual ?? (result.Outcome == Outcome.ReadbackMismatch ? null : detail);
                cached = detail?.Status;
                return result.Outcome;
            }
            detail = null;
            var baseline = cached;
            var write = patch switch
            {
                SetStaticBrightness b => driver.SetStaticBrightness(baseline, b.Percent, b.Confirmed),
                SetOnboard { Field: OnboardField.Color } c => driver.SetStaticColor(baseline, c.Value, c.Confirmed),
                SetOnboard { Field: OnboardField.Actuation } a => driver.SetActuation(baseline, a.Value, a.Confirmed),
                SetOnboard { Field: OnboardField.Sensitivity, Value: >= 10 and <= 200 } r =>
                    driver.SetRapidSensitivity(baseline, r.Value, r.Confirmed),
                SetOnboard { Field: OnboardField.Fn, Value: 0 or 1 } f => driver.SetFnMode(baseline, f.Value == 1, f.Confirmed),
                _ => null
            };
            if (write == null) return Outcome.Invalid;
            cached = write.Actual is int actual ? patch switch
            {
                SetStaticBrightness when baseline.Static is { } led => baseline with { Static = led with { Brightness = actual } },
                SetOnboard { Field: OnboardField.Color } when baseline.Static is { } led =>
                    baseline with { Static = led with { Color = (uint)actual } },
                SetOnboard { Field: OnboardField.Actuation } => baseline with { ActuationMm = actual / 100m },
                SetOnboard { Field: OnboardField.Sensitivity } => baseline with
                    { GlobalRapid = baseline.GlobalRapid with { PressMm = actual / 100m, ReleaseMm = actual / 100m } },
                SetOnboard { Field: OnboardField.Fn } => baseline with { FnMode = actual == 1 },
                _ => null
            } : null;
            return write.Outcome;
        }
        void Release() { driver?.Release(); driver = null; cached = null; detail = null; }
        return new("he", "asus rog", Read, Apply, Release, Release)
        {
            ApplyKeys = ApplyBatch,
            Recheck = id =>
            {
                cached = null;
                if (id == CapabilityId.KeyboardMatrix) { detail = driver?.ReadConfiguration(); return detail != null; }
                return id is CapabilityId.OnboardProfile or CapabilityId.StaticBrightness or CapabilityId.MagneticControls;
            }
        };
    }

    internal static IEnumerable<LivePeripheral> Lamps()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var paths = OmniLighting.DiscoverAsync(timeout.Token).GetAwaiter().GetResult();
        foreach (var path in paths)
        {
            bool omni = OmniLighting.IsOmni(path) && paths.Count(OmniLighting.IsOmni) == 1;
            // Keep the OS instance path private and never route writes by enumeration order.
            string id = omni ? "omni" : "lamp/" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant())))[..24];
            yield return LampBinding(path, id, omni ? "asus rog" : "lamp-array");
        }
    }

    private static LivePeripheral LampBinding(string path, string id, string vendor)
    {
        var light = new OmniLighting();
        Outcome Apply(Patch patch)
        {
            bool ok;
            switch (patch)
            {
                case StaticColor { Color: <= 0xffffff } color: ok = light.SetColor(color.Color); break;
                case LightsOff { Zone: null }: ok = light.Blackout(); break;
                case ReleaseLighting: light.Release(); ok = light.Health == Health.Healthy; break;
                default: return Outcome.Invalid;
            }
            return ok ? Outcome.Applied : light.Health == Health.Degraded ? Outcome.ReadbackMismatch : Outcome.Locked;
        }
        return new(id, vendor, _ => Lamp(light, path, id, vendor),
            Apply, () => light.Release(), () => light.Dispose())
        {
            Recheck = id =>
            {
                if (id != CapabilityId.Rgb) return false;
                if (light.Health == Health.Degraded) { light.Dispose(); light = new(); }
                return true;
            }
        };
    }

    private static Device Lamp(OmniLighting light, string path, string id, string vendor)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var state = light.PullDeviceAsync(path, timeout.Token).GetAwaiter().GetResult();
        string summary = state == null ? "LampArray · 待授权" :
            $"{state.LampCount} 颗 LampArray 灯珠 · {(state.IsConnected && state.IsAvailable ? "可用" : "当前不可用")}";
        if (state is { IsConnected: false }) light.Release();
        var rgb = new Lighting("LampArray", light.Notice, false, light.Claimed);
        return Device(id, vendor, DeviceCategory.Deck, summary,
            id == "omni" ? "ROG Omni Receiver" : $"Windows 动态光效 · {state?.LampArrayKind ?? "LampArray"}",
            new Slot(rgb, light.Access, light.Health))
            with { Connected = state?.IsConnected ?? true, Details = ["Windows Dynamic Lighting", light.Notice] };
    }

    internal static Device Keyboard(Adapter.MagneticKeyboard.Endpoint[] endpoints, FalchionStatus? profile, Driver? driver,
        int? color = null)
    {
        var wired = endpoints.Where(e => e.Pid == 0x1C7D).ToArray();
        bool online = wired.Length > 0;
        bool writable = driver?.ActuationAccess == Access.ReadWrite && profile is
            { Count: 6, Current: >= 1 and <= 6, Connection: 0, SoftwareMode: false };
        List<Slot> slots = [];
        if (profile != null)
        {
            var p = profile;
            if (p.Static is { } body)
                slots.Add(new(new StaticBrightness(body.Brightness) { Color = (uint)body.Color },
                    writable && Driver.SupportsStaticBrightness(p) ? driver!.StaticBrightnessAccess : Access.Read));
            var rapid = p.GlobalRapid;
            slots.Add(new(new MagneticControls((int)(p.ActuationMm * 100), (int)(rapid.PressMm * 100),
                Driver.SupportsRapidSensitivity(p), p.FnMode == true), writable ? Access.ReadWrite : Access.Read));
            var travel = new Travel(p.ActuationMm, rapid.PressMm, rapid.ReleaseMm, p.TopDeadZoneMm, p.BottomDeadZoneMm);
            var settings = new TriggerSettings(p.RapidTrigger, travel, ImmutableDictionary<Zone, Travel>.Empty,
                ImmutableDictionary<Key, Travel>.Empty);
            slots.Add(new(new RapidTrigger(settings, p.SpeedTap, "可在键盘矩阵调整死区或关闭 SpeedTap"), Access.Read, Tier: 2));
            slots.Add(new(new PollingRate(p.PollingHz, [p.PollingHz], "USB"), Access.Read));
            slots.Add(new(new ProfileSlot(p.Current, p.Count)
            {
                FnMode = p.FnMode,
                BodyLighting = p.Static is { } led ? $"静态  #{led.Color:X6}  ·  {led.Brightness}%" : $"效果 {p.Effect}"
            }, Access.Read));
        }
        var device = Device("he", "asus rog", DeviceCategory.Keyboard, online ? "USB HID 在线" : "未检测到键盘",
            "ROG Falchion Ace 75 HE", [.. slots]) with
        {
            Connected = online,
            OnboardMacroBank = new("he", new(false, false, 0, 0, 0, [], [],
                NotesZh: "普通层和 Fn 层单键改键已经真机验证。Gear Link 多步宏依赖电脑端服务，尚无已验证的 HID 板载协议。执一不模拟键鼠输入。",
                NotesEn: "Single-key remapping on the base and Fn layers has been tested on hardware. Gear Link multi-step macros require a PC service. No onboard HID protocol has been verified. Axis does not inject input."),
                [], 0, DateTimeOffset.MinValue, "Unsupported"),
            Details = [$"{wired.Select(e => e.Interface).Distinct().Count()} 个接口   /   {wired.Length} TLC",
                wired.Any(Kb.ControlCandidate) ? "MI_01   ·   FF00   /   65 B   ·   " + (writable ? "板载调节" : "只读") : "控制口未验证",
                .. color is int id ? [$"外观色码   {id:X2}   /   {Driver.Colorway(id) ?? "未采信"}"] : Array.Empty<string>(),
                .. profile == null ? Array.Empty<string>() : ProfileDetails(profile)]
        };
        return device.WithDetectedColorway(Driver.Colorway(color));
    }

    private static string[] ProfileDetails(FalchionStatus p)
    {
        var e = p.Escape;
        var panel = p.Panel;
        static string State(bool? on) => on switch { true => "开", false => "关", _ => "—" };
        static string Flags(IEnumerable<bool> bits) => string.Concat(bits.Select(b => b ? "1" : "0"));
        static string Rapid(FalchionRapid r) => $"启用位 {State(r.Enabled)} / 独立 {State(r.Independent)} / {r.PressMm:F2} ↑ {r.ReleaseMm:F2} mm";
        return [
            $"布局 {p.Layout} / 地区 {p.Nation} / 连接 {p.Connection} / 软件模式 {State(p.SoftwareMode)} / 动态照明 {State(p.DynamicLighting)}",
            $"RT 参数块   {Rapid(p.GlobalRapid)} / 连续 {State(p.GlobalRapid.Continuous)} / {p.GlobalRapid.KeyPages} 页 {p.GlobalRapid.KeyCount} 键",
            $"SOCD 配对   {p.SpeedPairs.Length} 组   {string.Join(" · ", p.SpeedPairs.Select(pair => $"{pair.First} + {pair.Second}"))}",
            $"ESC   类型 {e.TriggerType} / 目标 {e.Target} / 阈值 {e.TriggerMm:F2} / 触发 {e.ActuationMm:F2} / 死区 {e.TopDeadZoneMm:F2} · {e.BottomDeadZoneMm:F2} mm",
            $"ESC RT   {Rapid(e.Rapid)}",
            $"拨杆 {panel.Lever} / {Flags(panel.LeverModes)} / WT {State(panel.WTMode)} / 触控 {panel.TouchMode} / {Flags(panel.TouchModes)}",
            $"后滑 {panel.SlideBack} / 双击 {panel.DoubleTap} / 前滑 {panel.SlideForward} / 效果 {p.Effect} / 速度 {p.Static?.Speed} / 模拟 {State(p.Static?.Analog)}"
        ];
    }

    internal static ImmutableArray<string> Diagnostics()
    {
        var data = new List<string>();
        try
        {
            var files = Directory.EnumerateFiles(AppContext.BaseDirectory, "*", SearchOption.AllDirectories)
                .Select(Path.GetFileName).OfType<string>().ToArray();
            foreach (var name in new[] { "WinRing0", "WebView2", "MsIo", "NTIOLib" })
                data.Add($"{name}    /    {files.Count(f => f.Contains(name, StringComparison.OrdinalIgnoreCase))} 文件");
        }
        catch (Exception) { data.Add("部署目录未能核验"); }
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
            if (key?.GetValue("ImagePath") is string path)
            {
                path = path.Replace(@"\SystemRoot", Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    StringComparison.OrdinalIgnoreCase).Replace(@"\??\", "");
                if (Path.IsPathFullyQualified(path) && path.StartsWith(Environment.SystemDirectory, StringComparison.OrdinalIgnoreCase)
                    && File.Exists(path)) data.Add("PawnIO    /    " + System.Diagnostics.FileVersionInfo.GetVersionInfo(path).FileVersion);
            }
            data.AddRange(new Adapter.WindowsDisplay.Probe().ReadVirtualAdapters());
        }
        catch (Exception) { data.Add("驱动信息未能核验"); }
        return [.. data];
    }
}
