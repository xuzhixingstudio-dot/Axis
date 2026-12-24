using UniHub.Shared;

namespace UniHub.Core;

internal static partial class CapabilityRules
{
    public static (Outcome Status, Capability? Value) Evaluate(Capability current, Patch patch)
    {
        if (patch is MatrixEdit { Confirmed: false }) return (Outcome.ConfirmationRequired, null);
        if (current is DisplayDdc monitor)
        {
            if (patch is SetDisplaySizeMode mode && monitor.SupportsSizePreview && monitor.Items.TryGetValue(0xFF, out var item))
                return (Outcome.Applied, monitor with { Items = monitor.Items.SetItem(0xFF, item with { Value = mode.Centered ? 1 : 0 }) });
        }
        if (current is DeclarativeControls controls && patch is SetControl control)
            return Declarative(controls, control);
        if (current is DisplayDdc ddc && patch is SetVcp vcp)
            return Ddc(ddc, vcp);
        if (current is AudioRouting audio && patch is PatchEndpoint endpoint)
            return Audio(audio, endpoint);

        Capability? next = (current, patch) switch
        {
            (Dpi d, SetDpi p) when !p.Stages.IsDefault && (p.Stages.Length == d.Stages.Length || d.Stages.Length == 5 && p.Stages.Length == 4) &&
                p.ActiveIndex >= 0 && p.ActiveIndex < p.Stages.Length && p.Stages.All(x => d.Range.Contains(x))
                => d with { Stages = p.Stages, ActiveIndex = p.ActiveIndex, YStages = p.Stages },
            (PollingRate r, SetPollingRate p) when r.Options.Contains(p.Hz) => r with { Hz = p.Hz },
            (MouseSensor m, SetSensor p) when p.Settings is { LodMm: >= 1 and <= 3, RotationDeg: >= -30 and <= 30 }
                => m with { Settings = p.Settings },
            (PowerManagement, SetPowerManagement p) when p.SleepMinutes is >= 1 and <= 60 && Percent(p.LowPowerPercent)
                => new PowerManagement(p.SleepMinutes, p.LowPowerPercent),
            (Anc, SetAnc p) when Enum.IsDefined(p.Mode) => new Anc(p.Mode),
            (AudioBalance a, SetBalance p) when a.Step > 0 && Percent(p.GameChat) && p.GameChat % a.Step == 0
                => a with { GameChat = p.GameChat },
            (Eq e, SetEq p) when !p.Bands.IsDefault && p.Bands.Length == e.Bands.Length &&
                p.Bands.All(b => b is { Hz: >= 20 and <= 20000, GainDb: >= -12 and <= 12, Q: >= 0.1m and <= 12 })
                => e with { Bands = p.Bands },
            (GamepadTuning, SetGamepad p) when Percent(p.LeftDeadZone) && Percent(p.RightDeadZone) && Percent(p.Vibration)
                => new GamepadTuning(p.LeftDeadZone, p.RightDeadZone, p.Vibration),
            (AdaptiveTrigger, SetTriggers p) when Enum.IsDefined(p.Left) && Enum.IsDefined(p.Right)
                => new AdaptiveTrigger(p.Left, p.Right),
            (PowerPlan plan, SetPowerPlan p) when Enum.IsDefined(p.Mode)
                => plan with { Mode = p.Mode, UsbSelectiveSuspend = p.UsbSelectiveSuspend },
            (PlatformNetwork network, WakeTv) => network with { WakeRequests = network.WakeRequests + 1 },
            (RapidTrigger rt, DisableSocd) => rt with { SocdEnabled = false },
            (RapidTrigger rt, ApplyTrigger p) when p.Settings.Valid => rt with { Settings = p.Settings },
            (OnboardRemap, SetRemap p) when p.Bindings.All(pair => pair.Key.Layer is 0 or 1 &&
                Enum.IsDefined(pair.Key.Key) && Enum.IsDefined(pair.Value)) => new OnboardRemap(p.Bindings, p.LockWin),
            (Rgb rgb, SetRgb p) when Percent(p.Brightness) && rgb.Colors.Count == p.Colors.Count &&
                p.Colors.All(kv => rgb.Colors.ContainsKey(kv.Key) && rgb.Palette.Contains(kv.Value))
                => rgb with { Colors = p.Colors, Brightness = p.Brightness },
            (Rgb rgb, LightsOff { Zone: null }) => rgb with { Brightness = 0 },
            (OnboardProfile profile, SetProfile p) when p.Slot >= 1 && p.Slot <= profile.Count
                => profile with { Slot = p.Slot },
            (SwitchDebounce delay, SetDebounce p) when delay.Range.Contains(p.Milliseconds)
                => delay with { Milliseconds = p.Milliseconds },
            (DisplayTopology t, SetLayout p) when ValidLayout(t, p.Layout) => t with { Layout = p.Layout },
            (DisplayTopology t, SetHdr p) when t.Layout.Screens.TryGetValue(p.Output, out var screen) &&
                screen.Enabled && t.Outputs.Any(o => o.Id == p.Output && o.HdrSupported)
                => t with { Layout = t.Layout with
                    { Screens = t.Layout.Screens.SetItem(p.Output, screen with { Hdr = p.Enabled }) } },
            _ => Professional(current, patch)
        };
        return next is null ? (Outcome.Invalid, null) : (Outcome.Applied, next);
    }

    private static bool Percent(int n) => n is >= 0 and <= 100;

    private static bool ValidLayout(DisplayTopology topology, Layout layout) =>
        layout.Screens.Count == topology.Outputs.Length &&
        layout.Screens.TryGetValue(layout.Primary, out var primary) && primary.Enabled &&
        topology.Outputs.All(o => layout.Screens.TryGetValue(o.Id, out var s) &&
            (!s.Hdr || (o.HdrSupported && s.Enabled)));

    private static (Outcome, Capability?) Declarative(DeclarativeControls controls, SetControl p)
    {
        var item = controls.Items.FirstOrDefault(c => c.OperationId == p.OperationId);
        if (item is null || !ControlPolicy.Approved(item)) return (Outcome.Unapproved, null);
        if (item.Kind == Primitive.ReadonlyGauge) return (Outcome.Locked, null);
        var next = item with { Value = p.Value };
        if (!ControlPolicy.Approved(next)) return (Outcome.Invalid, null);
        return (Outcome.Applied, controls with { Items = controls.Items.Replace(item, next) });
    }

    private static (Outcome, Capability?) Ddc(DisplayDdc ddc, SetVcp p)
    {
        if (!ddc.Items.TryGetValue(p.Code, out var v)) return (Outcome.NotFound, null);
        if (v.Access == Access.Read || v.Health != Health.Healthy) return (Outcome.Locked, null);
        if (!v.Range.Contains(p.Value) || (!v.Options.IsDefaultOrEmpty && !v.Options.Contains(p.Value)))
            return (Outcome.Invalid, null);
        return (Outcome.Applied, ddc with { Items = ddc.Items.SetItem(p.Code, v with { Value = p.Value }) });
    }

    private static (Outcome, Capability?) Audio(AudioRouting audio, PatchEndpoint p)
    {
        if (!audio.Endpoints.TryGetValue(p.EndpointId, out var e)) return (Outcome.NotFound, null);
        if (p.Volume is < 0 or > 100 || (p.Volume is null && p.Muted is null && !p.MakeDefault))
            return (Outcome.Invalid, null);
        if (p.MakeDefault && e.Capture) return (Outcome.Invalid, null);
        if (p.MakeDefault && !audio.PolicyConfigEnabled) return (Outcome.PolicyDisabled, null);
        var next = e with { Volume = p.Volume ?? e.Volume, Muted = p.Muted ?? e.Muted };
        bool raises = next.Volume > e.Volume || (e.Muted && !next.Muted) ||
            (p.MakeDefault && audio.DefaultEndpoint != e.Id && !next.Muted);
        if (e.SoftLimit is int limit && next.Volume > limit && raises && !p.ConfirmLoud)
            return (Outcome.ConfirmationRequired, null);
        return (Outcome.Applied, audio with { Endpoints = audio.Endpoints.SetItem(e.Id, next),
            DefaultEndpoint = p.MakeDefault ? e.Id : audio.DefaultEndpoint });
    }
}
