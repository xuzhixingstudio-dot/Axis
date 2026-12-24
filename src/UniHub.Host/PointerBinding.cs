using UniHub.Shared;
using UniHub.Transport;
using Pointer = UniHub.Adapter.PointerHid;
using Query = UniHub.Adapter.PointerHid.Query;
using System.Collections.Immutable;

namespace UniHub.Host;

internal static partial class PeripheralReads
{
    internal static LivePeripheral PointerBinding(Dictionary<string, Func<Device, Patch, Device>> readbacks, Func<bool>? game = null,
        Pointer.Driver? driver = null)
    {
        var mouse = driver ?? new Pointer.Driver();
        Pointer.SynapseSettings? detail = null;
        Pointer.ReceiverStatus? receiver = null;
        DateTimeOffset buttonsSynced = DateTimeOffset.MinValue;
        PollingSettings settings = new(false, 1000, 8000);
        Pointer.SmartPolling? polling = null;
        string? warning = null;
        bool refresh = false;
        bool Restore()
        {
            if (polling == null) return true;
            polling.ForegroundChanged(false, TimeSpan.Zero);
            if (polling.RestorePending) polling.Retry(TimeSpan.Zero);
            var transition = polling.Tick(mouse, TimeSpan.FromMilliseconds(Environment.TickCount64 + 1000));
            if (polling.RestorePending)
            {
                warning = $"桌面回报率未恢复 · 目标 {settings.DesktopHz} · 实际 {transition?.ActualHz}";
                return false;
            }
            polling = null;
            settings = settings with { Enabled = false };
            return true;
        }
        void Release()
        {
            try { Restore(); }
            finally { polling = null; mouse.Release(); detail = null; receiver = null; settings = settings with { Enabled = false }; }
        }
        Device Read(Device? prior) => Project(true);
        readbacks["pointer"] = (_, _) => Project(false);
        Device Project(bool poll)
        {
            // Explicit sync must recheck the radio even when the last poll found a
            // sleeping mouse. Ordinary edits still project only verified readbacks.
            var device = Mouse(mouse, poll || refresh);
            if (mouse.ActiveLink != Pointer.ViperLink.Wireless) receiver = null;
            else if (mouse.Receiver is { } sample) receiver = sample;
            else if (receiver != null && (receiver.Connected == false || mouse.Current == null))
                receiver = receiver with { Connected = null, Quality = null };
            if (!device.Connected || mouse.Current == null) detail = null;
            if (!device.Connected) { refresh = false; return device; }
            if (refresh)
            {
                refresh = false;
                receiver = mouse.Receiver ?? mouse.ReadReceiver();
                detail = mouse.ReadSynapse();
                buttonsSynced = DateTimeOffset.UtcNow;
            }
            if (poll && polling != null && game != null)
            {
                var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
                polling.ForegroundChanged(game(), now);
                if (polling.Tick(mouse, now) is { } transition)
                {
                    warning = transition.Outcome == Outcome.Applied ? null :
                        $"回报率目标 {transition.RequestedHz} · 实际 {transition.ActualHz} · {transition.Outcome}";
                    device = Mouse(mouse);
                }
            }
            bool sleeping = ReceiverSleeping(receiver, mouse.Current != null);
            if (sleeping)
            {
                device = device with
                {
                    Connected = true, Label = "接收器在线 · 鼠标休眠",
                    Capabilities = device.Capabilities.ToImmutableDictionary(p => p.Key, p =>
                        p.Key == CapabilityId.ReceiverIndicators ? p.Value : p.Value with { Access = Access.Read })
                };
            }
            var pro = new PointerPro(receiver?.Firmware?.ToString(), sleeping ? null : receiver?.Connected,
                sleeping ? null : receiver?.Quality?.ToString(),
                detail?.Rotation is { } r ? new(r.Enabled, r.Degrees) : null,
                detail?.Tracking is { } t ? new(t.Enabled, t.Asymmetric, t.Distance, t.Lift, t.Landing) : null,
                detail?.Sensitivity is { } s ? new(s.Enabled, (SensitivityStyle)s.Mode, s.Samples) : null,
                [.. detail?.Buttons.Select(p => new UniHub.Shared.PointerBinding((PointerButton)p.Key.Button,
                    p.Key.Layer == Pointer.ButtonLayer.HyperShift, (ButtonAction)p.Value.Kind, p.Value.Code, p.Value.Y, p.Value.Modifiers)) ?? []],
                settings, Enum.GetValues<Pointer.ViperFeature>().ToImmutableDictionary(f => f.ToString(),
                    f => Pointer.ViperSupport.Evidence(f).ToString()), detail?.Profiles is { Maximum: 1, Active: 1 },
                warning)
                { ReceiverOnline = mouse.Presence.ReceiverOnline || receiver != null, MouseSleeping = sleeping };
            return device with
            {
                Capabilities = device.Capabilities.SetItem(pro.Id, new(pro, Access.ReadWrite)),
                OnboardMacroBank = ButtonShortcuts(device.Id, pro, buttonsSynced)
            };
        }
        Outcome Sensitivity(Pointer.SynapseSettings shown, SensitivityCurve curve)
        {
            try
            {
                var samples = curve.Samples;
                if (!curve.Nodes.IsDefaultOrEmpty)
                {
                    if (!samples.IsDefaultOrEmpty || curve.Mode != SensitivityStyle.Custom) return Outcome.Invalid;
                    samples = Pointer.SynapseCodec.Interpolate([.. curve.Nodes.Select(n => new Pointer.CurveNode(n.Offset, n.Speed))]);
                }
                var target = new Pointer.DynamicSensitivity(curve.Enabled, (Pointer.SensitivityMode)curve.Mode, samples);
                return Verified(mouse.WriteSensitivity(shown, target));
            }
            catch (ArgumentException) { return Outcome.Invalid; }
        }
        // The driver compares the displayed field on this handle and verifies it after SET.
        // Never publish an unverified target or reuse a snapshot after a failed comparison.
        Outcome Verified(Outcome result)
        {
            if (result is Outcome.Applied or Outcome.ReadbackMismatch or Outcome.Locked)
            {
                if (detail?.Buttons != mouse.LastEdit?.Buttons) buttonsSynced = DateTimeOffset.UtcNow;
                detail = mouse.LastEdit;
            }
            return result;
        }
        Outcome Professional(Patch patch)
        {
            if (patch is RefreshPointerPro) { refresh = true; return Outcome.Applied; }
            if (patch is SetSmartPolling p)
            {
                var policy = new Pointer.PollingPolicy(p.Value.DesktopHz, p.Value.GameHz);
                Pointer.SmartPolling next;
                try { next = new(policy, policy, TimeSpan.FromMilliseconds(300)); }
                catch (ArgumentOutOfRangeException) { return Outcome.Invalid; }
                if (!Restore()) return Outcome.ReadbackMismatch;
                if (p.Value.Enabled && (game == null || mouse.Current?.Hz != p.Value.DesktopHz)) return Outcome.Locked;
                settings = p.Value;
                warning = null;
                polling = settings.Enabled ? next : null;
                return Outcome.Applied;
            }
            if (detail is not { } shown) return Outcome.Locked;
            switch (patch)
            {
                case SetPointerRotation(var r):
                    var rotation = new Pointer.MouseRotation(r.Enabled, r.Degrees);
                    return Verified(mouse.WriteRotation(shown, rotation));
                case SetPointerTracking(var t):
                    var tracking = new Pointer.Tracking(t.Enabled, t.Asymmetric, t.Distance, t.Lift, t.Landing);
                    return Verified(mouse.WriteTracking(shown, tracking));
                case SetPointerSensitivity(var curve) when Enum.IsDefined(curve.Mode):
                    return Sensitivity(shown, curve);
                case SetPointerButton(var v) when Enum.IsDefined(v.Button) && Enum.IsDefined(v.Action) && v.ValidKeyFields():
                    var slot = new Pointer.ButtonSlot((Pointer.ViperButton)v.Button,
                        v.Shift ? Pointer.ButtonLayer.HyperShift : Pointer.ButtonLayer.Standard);
                    var button = new Pointer.ButtonBinding((Pointer.BindingKind)v.Action, v.Code, v.Y, v.Modifiers);
                    return Verified(mouse.WriteButton(shown, slot, button));
                default: return Outcome.Invalid;
            }
        }
        Outcome Apply(Patch patch)
        {
            try { return Write(patch); }
            catch (Exception) when (patch.Id switch
            {
                CapabilityId.Dpi => mouse.DpiLocked,
                CapabilityId.PollingRate => mouse.Locked,
                CapabilityId.LowBattery => mouse.ThresholdHealth == Health.Degraded,
                CapabilityId.ReceiverIndicators => mouse.IndicatorHealth == Health.Degraded,
                CapabilityId.PowerManagement => mouse.SleepHealth == Health.Degraded,
                _ => false
            }) { return Outcome.ReadbackMismatch; }
        }
        Outcome Write(Patch patch) => patch switch
        {
            { Id: CapabilityId.PointerPro } => Professional(patch),
            SelectDpiStage s => mouse.SelectStage(s.Index),
            SetDpi { Stages: [var dpi], ActiveIndex: 0 } when mouse.Stages == null => mouse.WriteDpiXY(dpi, dpi),
            SetDpi dpi when DpiTable(dpi, mouse.Stages) is { } table => mouse.WriteStages(table),
            SetDpiAxes a when mouse.Stages is { } current && (uint)a.Index < current.Stages.Length =>
                mouse.WriteStages(current with { Stages = current.Stages.SetItem(a.Index, new(a.X, a.Y)) }),
            SetLowBattery threshold => mouse.WriteThreshold(threshold.Percent),
            SetIndicators i when Enum.IsDefined(i.Left) && Enum.IsDefined(i.Middle) && Enum.IsDefined(i.Right) =>
                mouse.WriteIndicators(new((Pointer.DongleIndicator)i.Left, (Pointer.DongleIndicator)i.Middle, (Pointer.DongleIndicator)i.Right)),
            SelectStage s when mouse.Stages is { } table && (uint)s.Index < table.Stages.Length
                => mouse.WriteStages(table with { ActiveIndex = s.Index }),
            SetSleep { Minutes: >= 1 and <= 15 } s => mouse.WriteSleep(s.Minutes * 60),
            SetPollingRate rate => mouse.Write(rate),
            _ => Outcome.Invalid
        };
        return new("pointer", "razer", Read, Apply, Release, () => { Release(); mouse.Dispose(); })
        {
            Recheck = id => id switch
            {
                CapabilityId.PointerPro => refresh = true,
                CapabilityId.Dpi => !mouse.DpiLocked || mouse.Recheck(Pointer.ViperSetting.Dpi),
                CapabilityId.PollingRate => !mouse.Locked || mouse.Recheck(Pointer.ViperSetting.PollingRate),
                CapabilityId.LowBattery => mouse.ThresholdHealth == Health.Healthy || mouse.Recheck(Pointer.ViperSetting.Threshold),
                CapabilityId.ReceiverIndicators => mouse.IndicatorHealth == Health.Healthy || mouse.Recheck(Pointer.ViperSetting.Indicators),
                CapabilityId.PowerManagement => mouse.SleepHealth == Health.Healthy || mouse.Recheck(Pointer.ViperSetting.Sleep),
                _ => false
            }
        };
    }

    // A shortcut is the ordinary button assignment. Never offer a second writer or invent sequence storage.
    private static OnboardMacroBank ButtonShortcuts(string id, PointerPro pro, DateTimeOffset synced)
    {
        var buttons = Enum.GetValues<PointerButton>();
        var caps = new OnboardMacroCapabilities(false, true, buttons.Length, 0, 17,
            [OnboardMacroStepKind.KeyDown, OnboardMacroStepKind.KeyTap, OnboardMacroStepKind.KeyUp],
            [OnboardMacroRepeatMode.Once],
            NotesZh: "板载支持单键、媒体控制、DPI 切档和 8 位修饰组合键。可分别选择左右 Ctrl、Shift、Alt、Win。此型号的官方板载配置未开放多步序列宏。",
            NotesEn: "Onboard assignments support single keys, media controls, DPI switching and 8-bit shortcuts with left and right Ctrl, Shift, Alt and Win. The official onboard profile for this model does not expose multi-step macros.");
        var slots = ImmutableArray.CreateBuilder<OnboardMacroSlot>();
        foreach (var b in pro.Buttons.Where(b => !b.Shift).OrderBy(b => b.Button))
        {
            var held = Enumerable.Range(0, 8).Where(i => ((byte)b.Modifiers & (1 << i)) != 0)
                .Select(i => (ushort)(224 + i)).ToArray();
            ImmutableArray<OnboardMacroStep> steps = b.Action != ButtonAction.Key ? [] :
                [.. held.Select(k => new OnboardMacroStep(OnboardMacroStepKind.KeyDown, k)),
                 new(OnboardMacroStepKind.KeyTap, (ushort)b.Code),
                 .. held.Reverse().Select(k => new OnboardMacroStep(OnboardMacroStepKind.KeyUp, k))];
            slots.Add(new(Array.IndexOf(buttons, b.Button), b.Button.ToString(), steps,
                OnboardMacroRepeatMode.Once, 0, [b.Button.ToString()]));
        }
        return new(id, caps, slots.ToImmutable(), 0, synced, nameof(SetPointerButton));
    }

    internal static bool ReceiverSleeping(Pointer.ReceiverStatus? receiver, bool hasRate) =>
        receiver is { Connected: false } || receiver is { Firmware: not null, Connected: null } && !hasRate;

    internal static Pointer.DpiTable? DpiTable(SetDpi change, Pointer.DpiTable? current)
    {
        if (change.Stages.IsDefaultOrEmpty || change.Stages.Length > 5 ||
            (uint)change.ActiveIndex >= change.Stages.Length || change.Stages.Any(x => x is < 100 or > 50000)) return null;
        // Selecting an existing stage must preserve independent Y-axis settings.
        return new(change.ActiveIndex, [.. change.Stages.Select((x, i) =>
            current != null && i < current.Stages.Length && current.Stages[i].X == x
                ? current.Stages[i] : new Pointer.DpiStage(x, x))]);
    }

    internal static Device Mouse(Pointer.Driver mouse, bool poll = true)
    {
        if (poll) mouse.Pull(includeIndicators: true);
        var presence = mouse.Presence;
        var reports = mouse.Readings;
        List<Slot> slots = [];
        var dpi = mouse.CurrentDpi;
        bool timeout = reports.Any(r => r.Status == 4);
        if (dpi is { } xy) slots.Add(new(new Dpi(mouse.Stages is { } table ? [.. table.Stages.Select(s => s.X)] : [xy.X], mouse.Stages?.ActiveIndex ?? 0, new(100, 50000, 1))
            { YStages = mouse.Stages is { } axes ? [.. axes.Stages.Select(s => s.Y)] : [xy.Y] }, timeout ? Access.Read : mouse.DpiAccess, mouse.DpiHealth));
        if (mouse.Indicators is { } lights)
            slots.Add(new(new ReceiverIndicators((IndicatorMode)lights.First, (IndicatorMode)lights.Second,
                (IndicatorMode)lights.Third), mouse.IndicatorAccess, mouse.IndicatorHealth));
        if (mouse.LowBatteryPercent is int percent)
            slots.Add(new(new LowBattery(percent), mouse.ThresholdAccess, mouse.ThresholdHealth));
        if (mouse.SleepSeconds != null)
            slots.Add(new(new PointerPower(mouse.SleepSeconds / 60, mouse.LowBatteryPercent),
                timeout ? Access.Read : mouse.SleepAccess, mouse.SleepHealth));
        if (mouse.Current != null) slots.Add(new(mouse.Current, timeout ? Access.Read : mouse.Access, mouse.PollingHealth));
        else if (reports.FirstOrDefault(r => r.Query == Query.GetPollRate)?.Value is int hz)
            slots.Add(new(new PollingRate(hz, [hz], "GET"), Access.Read));
        if (reports.FirstOrDefault(r => r.Query == Query.GetFirmwareVersion) is { Value: int major } version)
            slots.Add(new(new FirmwareHealth($"{major}.{version.Second:D2}", "GET"), Access.Read));
        if (mouse.Battery != null) slots.Add(new(mouse.Battery, Access.Read));
        bool online = presence.WiredOnline || presence.ReceiverOnline;
        string label = !online ? "未检测到接口" : (presence.WiredOnline ? "有线接口在线" : "接收器在线") +
            (presence.ReceiverOnline && !presence.WiredOnline && timeout ? " · 鼠标休眠" : timeout ? " · 休眠或请求超时" :
                reports.Any(r => r.Value != null) ? " · 已收到设备数据" : " · 等待有效回读");
        var status = reports.IsEmpty ? "未取得报告" :
            string.Join(" / ", reports.Select(r => r.Status is byte s ? $"0x{s:X2}" : "无响应").Distinct());
        return new Device("pointer", "razer", DeviceCategory.Pointer, label, "Razer Viper V4 Pro",
            slots.ToImmutableDictionary(s => s.Value.Id))
        {
            Connected = online,
            Details = ["MI_03   /   91 B    ·    GET   " + status,
                dpi is { } stage ? $"X {stage.X}   Y {stage.Y}" : "DPI 待读取"]
        }.WithDetectedColorway(mouse.Colorway);
    }
}
