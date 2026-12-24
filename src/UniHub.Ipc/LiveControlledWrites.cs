using UniHub.Shared;

namespace UniHub.Ipc;

public sealed partial class LiveControlledHubClient
{
    private static int? ReadSetting(Device? device, OnboardField field) => field switch
    {
        OnboardField.Color => (int?)device?.Find<StaticBrightness>()?.Color,
        OnboardField.Actuation => device?.Find<MagneticControls>()?.Actuation,
        OnboardField.Sensitivity => device?.Find<MagneticControls>()?.Sensitivity,
        OnboardField.Fn when device?.Find<MagneticControls>() is { } m => m.Fn ? 1 : 0,
        _ => null
    };

    private string Mismatch(Write w)
    {
        var d = raw.Devices.GetValueOrDefault(w.DeviceId);
        string? actual = w.Change switch
        {
            SetOnboard s when ReadSetting(d, s.Field) is int value => (s with { Value = value }).Description,
            PatchEndpoint { MakeDefault: true } route when d?.Find<AudioRouting>() is { } audio =>
                audio.Endpoints.GetValueOrDefault(route.Communications ? audio.CommunicationsEndpoint ?? "" : audio.DefaultEndpoint)?.Label,
            SetMemoryLight => d?.Find<Lighting>()?.Memory?.Notice,
            SetLightEffect or StaticColor or LightsOff or RestoreLighting => d?.Find<Lighting>()?.Status,
            SetStaticBrightness => d?.Find<StaticBrightness>()?.Percent is int percent ? $"{percent}%" : null,
            SetAnc => d?.Find<Anc>()?.Mode.ToString(),
            SetDpiAxes axis when d?.Find<Dpi>() is { } axes && (uint)axis.Index < axes.Stages.Length =>
                $"{axes.Stages[axis.Index]} × {axes.Y(axis.Index)}",
            SetIndicators => d?.Find<ReceiverIndicators>()?.ToString(),
            SetLowBattery => d?.Find<LowBattery>()?.Percent.ToString(),
            SetBalance => d?.Find<AudioBalance>()?.GameChat.ToString(),
            SetAutoPowerOff => d?.Find<AutoPowerOff>()?.Minutes.ToString(),
            RestoreRgbGains => d?.Find<DisplayDdc>() is { } rgb ? string.Join("/", Gains.Select(c => rgb.Items.GetValueOrDefault(c)?.Value.ToString() ?? "—")) : null,
            SetSidetone => d?.Find<Sidetone>()?.Level.ToString(),
            SetSleep => d?.Find<PointerPower>()?.SleepMinutes.ToString(),
            SetPollingRate => d?.Find<PollingRate>()?.Hz.ToString(),
            SelectStage => d?.Find<Dpi>() is { } stages ? $"档位 {stages.ActiveIndex + 1}" : null,
            SetDpi => d?.Find<Dpi>() is { } dpi ? $"{string.Join("/", dpi.Stages)} · 档位 {dpi.ActiveIndex + 1}" : null,
            SetDisplayTuning t => d?.Find<DisplayDdc>()?.Items.GetValueOrDefault((byte)t.Field)?.Value.ToString(),
            SetDisplayPicturePreset => d?.Find<DisplayDdc>()?.Items.GetValueOrDefault((byte)0xE0)?.Value.ToString(),
            SetDisplaySizeMode => d?.Find<DisplayDdc>()?.Items.GetValueOrDefault((byte)0xFF)?.Value.ToString(),
            SetAmbientSound => d?.Find<AmbientSound>()?.ToString(),
            SetInzoneMicrophone when d?.Find<GameAudio>() is { } mic => $"{mic.Gain} / {mic.Muted}",
            MatrixEdit edit when d?.Find<KeyboardMatrix>() is { } matrix => MatrixActual(matrix, edit),
            SetPointerButton(var button) => d?.Find<PointerPro>()?.Buttons.FirstOrDefault(b =>
                b.Button == button.Button && b.Shift == button.Shift)?.ToString(),
            { Id: CapabilityId.PointerPro } => d?.Find<PointerPro>()?.ToString(),
            ControlScreen => d?.Find<DisplayNetworkControl>()?.Status,
            SetVcp v => d?.Find<DisplayDdc>()?.Items.GetValueOrDefault(v.Code)?.Value.ToString(),
            _ => null
        };
        var target = w.Change switch
        {
            SetPointerButton(var button) => button.ToString(),
            SetOnboard s => s.Description,
            SetStaticBrightness b => $"{b.Percent}%",
            SetDpi s => $"{string.Join("/", s.Stages)} · 档位 {s.ActiveIndex + 1}",
            SelectStage s => $"档位 {s.Index + 1}",
            SetVcp v => v.Value.ToString(),
            SetAnc a => a.Mode.ToString(),
            SetDpiAxes a => $"{a.X} × {a.Y}",
            SetLowBattery b => b.Percent.ToString(),
            SetIndicators i => $"{i.Left}/{i.Middle}/{i.Right}",
            SetBalance b => b.GameChat.ToString(),
            SetAutoPowerOff t => t.Minutes.ToString(),
            RestoreRgbGains => "100/100/100",
            SetSidetone tone => tone.Level.ToString(),
            SetSleep sleep => sleep.Minutes.ToString(),
            SetPollingRate rate => rate.Hz.ToString(),
            SetLightEffect e => $"{e.Effect} #{e.Color:X6}",
            SetMemoryLight m => $"{m.Action} #{m.Color:X6}",
            StaticColor c => $"#{c.Color:X6}",
            LightsOff => "熄灯",
            RestoreLighting => "基线灯效",
            PatchEndpoint { MakeDefault: true } route => route.Communications ? "默认通信" : "默认播放",
            PatchEndpoint port => port.Volume?.ToString() ?? (port.Muted == true ? "静音" : "解除静音"),
            _ => w.Change.ToString()
        };
        return $"回读未确认 · 目标 {target} · 实际 {actual ?? "未知"} · 请在专注页重试";
    }

    private static string? MatrixActual(KeyboardMatrix matrix, MatrixEdit edit)
    {
        ushort? id = edit switch
        {
            SetKeyActuation a => a.KeyId, SetKeyDeadzone z => z.KeyId, SetKeyBinding b => b.KeyId,
            SetKeyRapidTrigger r => r.KeyId, _ => null
        };
        return edit switch
        {
            SetGlobalDeadzone => $"{matrix.GlobalTopMm} / {matrix.GlobalBottomMm} mm",
            DeviceDynamicLighting => matrix.DynamicLighting?.ToString(),
            DisableSpeedTap => matrix.SpeedTap?.ToString(),
            SetKeyboardEffect => matrix.Effects.FirstOrDefault(b => b.Effect == matrix.CurrentEffect)?.ToString(),
            SetTouchBar => matrix.TouchBar.ToString(),
            SetSideLever => matrix.SideLever.ToString(),
            _ => matrix.Keys.FirstOrDefault(k => k.KeyId == id)?.ToString()
        };
    }

    private Outcome Apply(Write write, CancellationToken cancellationToken = default)
    {
        var (id, change) = write;
        if (change is SetDisplayTuning tuning)
            return Enum.IsDefined(tuning.Field) ? Apply(new(id, new SetVcp((byte)tuning.Field, tuning.Value))) : Outcome.Invalid;
        if (change is SetDisplayPicturePreset preset)
            return Enum.IsDefined(preset.Preset) ? Apply(new(id, new SetVcp(0xE0, (int)preset.Preset))) : Outcome.Invalid;
        if (size != null && change.Id is CapabilityId.DisplayDdc or CapabilityId.DisplayTopology) return Outcome.Locked;
        if (!raw.Devices.TryGetValue(id, out var device)) return Outcome.NotFound;
        if (!device.Connected) return Outcome.Disconnected;
        if (change is RefreshDisplayDdc refresh)
        {
            if (refresh.Group is { } group && !Enum.IsDefined(group)) return Outcome.Invalid;
            if (!id.StartsWith(Monitor, StringComparison.Ordinal) || controls.RefreshDdc == null ||
                device.Find<DisplayDdc>() == null || Handle(id, device.VendorKey) != HandleState.Acquired ||
                Handle(Display, Windows) != HandleState.Acquired || controls.Display.Deadline != null ||
                raw.Devices.GetValueOrDefault(Display)?.Find<DisplayTopology>()?.Layout.Screens
                    .GetValueOrDefault(id[Monitor.Length..])?.Enabled != true) return Outcome.Locked;
            try
            {
                var actual = controls.RefreshDdc(id[Monitor.Length..], refresh.Group);
                Update(id, actual);
                return actual.Items.IsEmpty ? Outcome.Disconnected : Outcome.Applied;
            }
            catch (Exception) { return Outcome.Disconnected; }
        }
        var slot = Project(device).Capabilities.GetValueOrDefault(change.Id);
        if (slot is not { Access: Access.ReadWrite, Health: Health.Healthy, Tier: 1 }) return Outcome.Locked;
        if (slot.Value is Lighting rgb && (change is SetMemoryLight && rgb.MemoryHealth == Health.Degraded ||
            change is not SetMemoryLight && rgb.BoardHealth == Health.Degraded ||
            change is StaticColor or LightsOff { Zone: null } or RestoreLighting && rgb.MemoryHealth == Health.Degraded))
            return Outcome.Locked;
        Outcome result;
        try
        {
            result = (id, slot.Value, change) switch
            {
                (Audio, GameAudio, _) => GameSound(change),
                (Audio, AudioRouting, PatchEndpoint patch) => Endpoint(patch),
                (Network, PowerPlan plan, SetPowerPlan patch) => Power(plan, patch),
                (Network, PlatformNetwork network, WakeTv) => Wake(network),
                (Display, DisplayTopology, SetLayout or SetHdr) => Preview(change),
                (_, DisplayDdc { SupportsSizePreview: true }, SetDisplaySizeMode mode)
                    when id.StartsWith(Monitor, StringComparison.Ordinal) => StartSize(id, mode.Centered),
                (_, DisplayDdc ddc, RestoreRgbGains) when id.StartsWith(Monitor, StringComparison.Ordinal)
                    => RestoreGains(id, ddc),
                (_, DisplayDdc ddc, SetVcp patch) when id.StartsWith(Monitor, StringComparison.Ordinal)
                    => Vcp(id, ddc, patch),
                _ when Bindings.FirstOrDefault(p => p.Id == id) is { } binding
                    => ApplyPeripheral(binding, device, change, cancellationToken),
                _ => Outcome.Locked
            };
        }
        catch (Exception)
        {
            // A transport can throw after the device accepted the write.
            result = change is WakeTv ? Outcome.Disconnected : Outcome.ReadbackMismatch;
        }
        if (result == Outcome.ReadbackMismatch)
        {
            if (change is RestoreRgbGains)
            {
                var actual = raw.Devices[id].Find<DisplayDdc>();
                // The driver stops on the first failure. Later untouched gains are not faults.
                var affected = Gains.Where(code => actual?.Items.GetValueOrDefault(code)?.Health == Health.Degraded).ToArray();
                if (affected.Length == 0)
                    affected = [.. Gains.Where(code => actual?.Items.GetValueOrDefault(code)?.Value != 100).Take(1)];
                foreach (byte code in affected) Degrade(new(id, change.Id, code));
            }
            else if (change is SetDisplaySizeMode) Degrade(new(id, change.Id, 0xff));
            else if (change is PatchEndpoint port) Degrade(new(EndpointKey(port.EndpointId), change.Id));
            else if (id == "board" && change.Id == CapabilityId.Rgb)
            {
                var lighting = raw.Devices[id].Find<Lighting>();
                if (change is SetMemoryLight || lighting?.MemoryHealth == Health.Degraded) Degrade(new(Ram, change.Id));
                if (change is not SetMemoryLight && (lighting?.MemoryHealth != Health.Degraded ||
                    lighting.BoardHealth == Health.Degraded)) Degrade(new(BoardLight, change.Id));
            }
            else Degrade(new(id, change.Id, (change as SetVcp)?.Code));
        }
        return result;
    }

    private Outcome StartSize(string id, bool centered)
    {
        if (controls.SizePreview == null || controls.Display.Deadline != null || controls.Display.RollbackFailed ||
            Handle(Display, Windows) != HandleState.Acquired) return Outcome.Locked;
        try { size = controls.SizePreview(id[Monitor.Length..]); }
        catch (Exception) { return Outcome.Disconnected; }
        sizeDevice = id;
        try
        {
            size.PreviewCentered(centered);
            var ddc = raw.Devices[id].Find<DisplayDdc>()!;
            // The size transaction already performed two independent hardware reads and verified topology.
            if (ddc.Items.TryGetValue(0xFF, out var mode))
                Update(id, ddc with { Items = ddc.Items.SetItem(0xFF, mode with { Value = centered ? 1 : 0 }) });
            return Outcome.Applied;
        }
        catch (Exception)
        {
            if (size.RollbackError == null) ResolveSize(false);
            return Outcome.ReadbackMismatch;
        }
    }

    private Outcome ApplyPeripheral(Transport.LivePeripheral binding, Device device, Patch change, CancellationToken cancellationToken)
    {
        if (change is SetPointerButton(var button))
        {
            if (!Enum.IsDefined(button.Button) || !Enum.IsDefined(button.Action) || !button.ValidKeyFields() ||
                button.Shift && button.Action == ButtonAction.HyperShift) return Outcome.Invalid;
            if (device.Find<PointerPro>() is not { Editable: true, Buttons.IsDefaultOrEmpty: false } pro ||
                !pro.Buttons.Any(b => b.Button == button.Button && b.Shift == button.Shift) ||
                button.RemovesLastClick(pro)) return Outcome.Locked;
        }
        if (change is SetStaticBrightness brightness)
        {
            if (brightness.Percent is < 0 or > 100) return Outcome.Invalid;
            if (!brightness.Confirmed) return Outcome.ConfirmationRequired;
        }
        if (change is SetOnboard { Confirmed: false } or SetIndicators { Confirmed: false })
            return Outcome.ConfirmationRequired;
        Outcome result;
        try
        {
            result = change is ApplyKeyBatch batch
                ? binding.ApplyKeys?.Invoke(batch, cancellationToken) ?? Outcome.Locked
                : binding.Apply(change);
        }
        catch (Exception) { return Outcome.Disconnected; }
        if (result is not (Outcome.Applied or Outcome.ReadbackMismatch) &&
            !(change is ApplyKeyBatch && result is Outcome.Partial or Outcome.Locked)) return result;
        var actual = VerifiedReadbacks.TryGetValue(device.Id, out var verified)
            ? verified(device, change) : binding.Read(device);
        Put(actual);
        if (result == Outcome.Applied && change is SetPointerButton(var requested) &&
            actual.Find<PointerPro>()?.Buttons.FirstOrDefault(b =>
                b.Button == requested.Button && b.Shift == requested.Shift) != requested) return Outcome.ReadbackMismatch;
        if (result == Outcome.Applied && change is SetDpi dpi &&
            (actual.Find<Dpi>() is not { } observed || observed.ActiveIndex != dpi.ActiveIndex ||
                !observed.Stages.SequenceEqual(dpi.Stages))) return Outcome.ReadbackMismatch;
        if (result == Outcome.Applied && change is SetAmbientSound ambient &&
            actual.Find<AmbientSound>() != new AmbientSound(ambient.Level, ambient.VoiceFocus))
            return Outcome.ReadbackMismatch;
        if (result == Outcome.Applied && change is SetOnboard setting && ReadSetting(actual, setting.Field) != setting.Value)
            return Outcome.ReadbackMismatch;
        if (result == Outcome.Applied && change is SetIndicators modes &&
            actual.Find<ReceiverIndicators>() != new ReceiverIndicators(modes.Left, modes.Middle, modes.Right))
            return Outcome.ReadbackMismatch;
        if (result == Outcome.Applied && change is SetStaticBrightness target &&
            actual.Find<StaticBrightness>()?.Percent != target.Percent) return Outcome.ReadbackMismatch;
        return result;
    }

    private Outcome GameSound(Patch patch)
    {
        if (controls.ApplyGameAudio == null || controls.ReadGameAudio == null ||
            Handle("headset", "sony") != HandleState.Acquired) return Outcome.Locked;
        var result = controls.ApplyGameAudio(patch);
        if (result is not (Outcome.Applied or Outcome.ReadbackMismatch)) return result;
        if (patch is SetInzoneMicrophone) Update(Audio, controls.ReadAudio());
        var actual = controls.ReadGameAudio();
        Update(Audio, actual);
        if (result == Outcome.Applied && patch is SetEqProfile profile &&
            (actual.Selected with { Gains = profile.Profile.Gains } != profile.Profile ||
             !actual.Selected.Gains.SequenceEqual(profile.Profile.Gains))) return Outcome.ReadbackMismatch;
        if (result == Outcome.Applied && patch is SetInzoneMicrophone m && (actual.MicrophoneId != m.EndpointId ||
            m.Gain.HasValue && actual.Gain != m.Gain || m.Muted.HasValue && actual.Muted != m.Muted))
            return Outcome.ReadbackMismatch;
        return result;
    }

    private Outcome Endpoint(PatchEndpoint patch)
    {
        if (patch.Communications && !patch.MakeDefault) return Outcome.Invalid;
        if (patch.Volume is < 0 or > 100 || patch is { Volume: null, Muted: null, MakeDefault: false }) return Outcome.Invalid;
        if (failed.Contains(new(EndpointKey(patch.EndpointId), CapabilityId.AudioRouting))) return Outcome.Locked;
        AudioRouting audio;
        try { audio = controls.ReadAudio(); }
        catch (Exception) { return Outcome.Disconnected; }
        Update(Audio, audio);
        if (!audio.Endpoints.TryGetValue(patch.EndpointId, out var port)) return Outcome.NotFound;
        if (patch.MakeDefault && port.DefaultSwitchRestriction != null) return Outcome.Locked;
        if (patch.MakeDefault && !audio.PolicyConfigEnabled) return Outcome.PolicyDisabled;
        if (patch.MakeDefault && port.Capture) return Outcome.Invalid;
        if (port.LinkedDevice is { } linked &&
            (!raw.Devices.TryGetValue(linked, out var parent) || !parent.Connected ||
             Handle(linked, parent.VendorKey) != HandleState.Acquired)) return Outcome.Locked;
        int volume = patch.Volume ?? port.Volume;
        bool raises = volume > port.Volume || port.Muted && patch.Muted == false;
        if (port.SoftLimit is int limit && (patch.MakeDefault || raises && volume > limit) && !patch.ConfirmLoud)
            return Outcome.ConfirmationRequired;

        // Verify each step before advancing. A failed reduction must never be followed by unmute.
        IEnumerable<PatchEndpoint> Steps()
        {
            if (patch.Muted == true) yield return patch with { Volume = null, MakeDefault = false, Communications = false };
            if (patch.Volume != null) yield return patch with { Muted = null, MakeDefault = false, Communications = false };
            if (patch.Muted == false) yield return patch with { Volume = null, MakeDefault = false, Communications = false };
            if (patch.MakeDefault) yield return patch with { Volume = null, Muted = null };
        }
        foreach (var step in Steps())
        {
            var result = controls.ApplyAudio(step);
            if (result is not (Outcome.Applied or Outcome.ReadbackMismatch)) return result;
            audio = controls.ReadAudio();
            Update(Audio, audio);
            if (result != Outcome.Applied) return result;
            if (!audio.Endpoints.TryGetValue(step.EndpointId, out var actual) ||
                step.MakeDefault && (step.Communications ? audio.CommunicationsEndpoint : audio.DefaultEndpoint) != step.EndpointId ||
                step.Volume is int level && level != actual.Volume ||
                step.Muted is bool mute && mute != actual.Muted) return Outcome.ReadbackMismatch;
        }
        var final = audio.Endpoints[patch.EndpointId];
        if (final.Capture && raw.Devices[Audio].Find<GameAudio>() is { } settings && settings.MicrophoneId == final.Id)
            Update(Audio, settings with { Gain = final.Volume, Muted = final.Muted });
        return (patch.Volume == null || patch.Volume == final.Volume) && (patch.Muted == null || patch.Muted == final.Muted)
            ? Outcome.Applied : Outcome.ReadbackMismatch;
    }

    private static readonly byte[] Gains = [0x16, 0x18, 0x1A];

    private Outcome RestoreGains(string id, DisplayDdc ddc)
    {
        if (controls.RestoreRgbDefaults == null || Gains.Any(code =>
            ddc.Items.GetValueOrDefault(code) is not { Access: Access.ReadWrite, Health: Health.Healthy }))
            return Outcome.Locked;
        Outcome outcome;
        DisplayDdc actual;
        try { (outcome, actual) = controls.RestoreRgbDefaults(id[Monitor.Length..]); }
        catch (IOException) { return Outcome.Disconnected; }
        Update(id, actual);
        return outcome == Outcome.Applied && Gains.Any(c => actual.Items.GetValueOrDefault(c)?.Value != 100)
            ? Outcome.ReadbackMismatch : outcome;
    }

    private Outcome Vcp(string id, DisplayDdc ddc, SetVcp patch)
    {
        if (ddc.Items.GetValueOrDefault(patch.Code) is not { Access: Access.ReadWrite, Health: Health.Healthy } item)
            return Outcome.Locked;
        if (!item.Range.Contains(patch.Value) || patch.Code == 0x60 && item.Options.IsDefaultOrEmpty ||
            !item.Options.IsDefaultOrEmpty && !item.Options.Contains(patch.Value)) return Outcome.Invalid;
        Screen? panel;
        try { panel = controls.Display.Read().Outputs.SingleOrDefault(s => s.Id == id[Monitor.Length..]); }
        catch (Exception) { return Outcome.Disconnected; }
        if (panel == null || panel.Virtual || panel.Model != raw.Devices[id].Model) return Outcome.Locked;
        Outcome result;
        DisplayDdc actual;
        // The controller reports SET/verification failures explicitly. A failed opening GET has no SET.
        try { (result, actual) = controls.ApplyVcp(id[Monitor.Length..], patch); }
        catch (IOException) { return Outcome.Disconnected; }
        Update(id, actual);
        if (result != Outcome.Applied) return result;
        return actual.Items.GetValueOrDefault(patch.Code)?.Value == patch.Value ? Outcome.Applied : Outcome.ReadbackMismatch;
    }

    private Outcome Power(PowerPlan plan, SetPowerPlan patch)
    {
        if (!Enum.IsDefined(patch.Mode) || patch.UsbSelectiveSuspend != plan.UsbSelectiveSuspend) return Outcome.Invalid;
        controls.SetPower(patch.Mode);
        var (name, actual) = controls.ReadPower();
        if (actual != null) Update(Network, actual, name);
        return actual?.Mode == patch.Mode ? Outcome.Applied : Outcome.ReadbackMismatch;
    }

    private Outcome Wake(PlatformNetwork network)
    {
        if (string.IsNullOrEmpty(network.WakeTarget)) return Outcome.Locked;
        controls.Wake();
        Update(Network, network with { WakeRequests = ++wakes });
        return Outcome.Applied;
    }

    private Outcome Preview(Patch patch)
    {
        if (controls.Display.RollbackFailed || layoutUnverified) return Outcome.Locked;
        DisplayTopology top;
        try { top = controls.Display.Read(); }
        catch (Exception) { return Outcome.Disconnected; }
        var layout = top.Layout;
        if (patch is SetHdr hdr)
        {
            if (!layout.Screens.TryGetValue(hdr.Output, out var screen) || !screen.Enabled ||
                !top.Outputs.Any(s => s.Id == hdr.Output && s.HdrSupported)) return Outcome.Invalid;
            layout = layout with { Screens = layout.Screens.SetItem(hdr.Output, screen with { Hdr = hdr.Enabled }) };
        }
        else if (patch is SetLayout set) layout = set.Layout;
        if (layout.Screens.Count != top.Outputs.Length ||
            !layout.Screens.TryGetValue(layout.Primary, out var primary) || !primary.Enabled ||
            top.Outputs.Any(o => !layout.Screens.TryGetValue(o.Id, out var state) ||
                state.Hdr && (!state.Enabled || !o.HdrSupported))) return Outcome.Invalid;
        try
        {
            originalLayout ??= top.Layout;
            controls.Display.Preview(layout);
            Update(Display, controls.Display.Read());
            return Outcome.Applied;
        }
        catch
        {
            if (!controls.Display.RollbackFailed) EndPreview();
            throw;
        }
    }
}
