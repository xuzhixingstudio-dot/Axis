using System.Collections.Immutable;
using UniHub.Adapter.MagneticKeyboard;
using UniHub.Shared;
using Edit = UniHub.Adapter.MagneticKeyboard.FalchionEdit;

namespace UniHub.Host;

internal static partial class PeripheralReads
{
    private static KeyboardMatrix Matrix(FalchionStatus status, FalchionConfiguration? detail)
    {
        static int Mask(ImmutableArray<bool> modes) => modes.Select((v, i) => v ? 1 << i : 0).Sum();
        var panel = status.Panel;
        var keys = detail?.Keys.Select(k => new MatrixKey(k.Key.Index, k.Key.Label, k.Key.Row, k.Key.Column,
            k.Key.WidthUnits, k.ActuationMm, k.TopMm, k.BottomMm, k.Rapid.PressMm, k.Rapid.ReleaseMm,
            k.Rapid.Enabled, k.Rapid.Continuous == true, (k.Primary as FalchionBinding.Normal)?.Target,
            (k.Fn as FalchionBinding.Normal)?.Target, k.Key.FnAssignable, k.Key.X / 46m, k.Rapid.Independent));
        var banks = detail?.Lights.Values.OrderBy(l => l.Effect).Select(l => new EffectBank((KeyboardEffect)l.Effect,
            l.Speed, l.Direction, detail.Analog.TryGetValue(l.Effect, out var a) ? a : null,
            l.Colors.IsEmpty ? null : l.Colors[0], l.Brightness, FalchionLight.SpeedCodes(l.Effect)));
        return new([.. keys ?? []], (KeyboardEffect)status.Effect, [.. banks ?? []],
            new(panel.TouchMode, Mask(panel.TouchModes), ImmutableDictionary<Swipe, int>.Empty
                .Add(Swipe.Backward, panel.SlideBack).Add(Swipe.Forward, panel.SlideForward).Add(Swipe.DoubleTap, panel.DoubleTap)),
            new(panel.Lever, Mask(panel.LeverModes)), status.Current)
        {
            GlobalTopMm = status.TopDeadZoneMm, GlobalBottomMm = status.BottomDeadZoneMm,
            DynamicLighting = status.DynamicLighting, SpeedTap = status.SpeedTap
        };
    }

    internal static FalchionBatchResult ApplyKeys(Driver driver, FalchionConfiguration snapshot, ApplyKeyBatch batch,
        CancellationToken cancellationToken)
    {
        if (batch.Profile != snapshot.Status.Current) return new(Outcome.Locked, null);
        if (batch.Edits.IsDefaultOrEmpty || batch.Edits.Length > snapshot.Keys.Length) return new(Outcome.Invalid, null);
        List<Edit> changes = [];
        foreach (var edit in batch.Edits)
        {
            if (edit is not (SetKeyActuation or SetKeyDeadzone or SetKeyRapidTrigger or SetKeyBinding or SetGlobalDeadzone) ||
                edit is SetGlobalDeadzone && batch.Edits.Length != 1 ||
                Translate(edit, snapshot) is not { } change) return new(Outcome.Invalid, null);
            if (!edit.Confirmed) return new(Outcome.ConfirmationRequired, null);
            changes.Add(change);
        }
        return driver.ApplyBatch(snapshot, changes, confirmed: true, cancellationToken);
    }

    internal static Edit? Translate(MatrixEdit edit, FalchionConfiguration? snapshot)
    {
        static Edit Mode(FalchionPanelKind panel, byte mode, bool? enabled) => enabled is bool value
            ? new Edit.Enable(panel, mode, value) : new Edit.Mode(panel, mode);
        return edit switch
        {
            SetGlobalDeadzone { TopMm: >= 0 and <= .5m, BottomMm: >= 0 and <= .5m } z =>
                new Edit.Zones(null, SetKeyDeadzone.Step(z.TopMm), SetKeyDeadzone.Step(z.BottomMm)),
            DeviceDynamicLighting light => new Edit.DeviceDynamicLighting(light.Enabled),
            DisableSpeedTap => new Edit.DisableSpeedTap(),
            SetKeyActuation a => new Edit.Actuation(a.KeyId, a.Mm),
            SetKeyDeadzone { TopMm: >= 0 and <= .5m, BottomMm: >= 0 and <= .5m } z =>
                new Edit.Zones(z.KeyId, SetKeyDeadzone.Step(z.TopMm), SetKeyDeadzone.Step(z.BottomMm)),
            SetKeyRapidTrigger r => new Edit.Rapid(r.KeyId, r.Enabled, r.Continuous, r.Independent, r.PressMm, r.ReleaseMm),
            SetKeyBinding b => new Edit.Remap(b.KeyId, b.Fn, b.Target),
            SetTouchBar { Gesture: null, Target: null } t => Mode(FalchionPanelKind.Touch, t.Mode, t.Enabled),
            SetTouchBar { Gesture: Swipe g, Target: ushort key, Enabled: null } when Enum.IsDefined(g) =>
                new Edit.Gesture(g switch { Swipe.Forward => FalchionGesture.Forward,
                    Swipe.Backward => FalchionGesture.Backward, _ => FalchionGesture.DoubleTap }, key),
            SetSideLever l => Mode(FalchionPanelKind.Lever, l.Mode, l.Enabled),
            SetKeyboardEffect { AnalogLight: bool a, Effect: KeyboardEffect.Static, Speed: null,
                Direction: null, Brightness: null, Color: null } => new Edit.StaticAnalog(a),
            SetKeyboardEffect { AnalogLight: null } e when Enum.IsDefined(e.Effect) &&
                snapshot != null && snapshot.Lights.TryGetValue((FalchionEffect)e.Effect, out var bank) &&
                (e.Color == null || !bank.Colors.IsEmpty && e.Color <= 0xffffff) =>
                new Edit.Lighting(bank with { Brightness = e.Brightness ?? bank.Brightness, Speed = e.Speed ?? bank.Speed,
                    Direction = e.Direction ?? bank.Direction, Colors = e.Color is uint c ? bank.Colors.SetItem(0, c) : bank.Colors }),
            _ => null
        };
    }
}
