using System.Collections.Immutable;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Core;

internal static partial class CapabilityRules
{
    private static Capability? Professional(Capability current, Patch patch) => (current, patch) switch
    {
        (Dpi d, SelectDpiStage p) when (uint)p.Index < d.Stages.Length => d with { ActiveIndex = p.Index },
        (Dpi d, SetDpiAxes p) when (uint)p.Index < d.Stages.Length && d.Range.Contains(p.X) && d.Range.Contains(p.Y)
            => d with { Stages = d.Stages.SetItem(p.Index, p.X), YStages = (d.YStages.IsEmpty ? d.Stages : d.YStages).SetItem(p.Index, p.Y) },
        (PointerPro p, RefreshPointerPro) => p,
        (PointerPro p, SetPointerRotation(var r)) when r.Degrees is >= -44 and <= 44 => p with { Rotation = r },
        (PointerPro p, SetPointerTracking(var t)) when t.Distance is >= 1 and <= 3 && t.Lift is >= 2 and <= 26 &&
            t.Landing >= 1 && t.Landing < t.Lift => p with { Tracking = t },
        (PointerPro p, SetPointerSensitivity(var s)) when Enum.IsDefined(s.Mode) &&
            (s.Mode != SensitivityStyle.Custom || s.Nodes.Length is >= 3 and <= 5 || s.Samples.Length == 250)
            => p with { Sensitivity = s },
        (PointerPro p, SetPointerButton(var b)) when Enum.IsDefined(b.Button) && Enum.IsDefined(b.Action)
            && b.ValidKeyFields() && !b.RemovesLastClick(p) && !(b.Shift && b.Action == ButtonAction.HyperShift)
            => p with { Buttons = p.Buttons.RemoveAll(x => x.Button == b.Button && x.Shift == b.Shift).Add(b) },
        (PointerPro p, SetSmartPolling(var s)) when Rate(s.DesktopHz) && Rate(s.GameHz) && s.GameHz >= s.DesktopHz
            => p with { Polling = s },
        (KeyboardMatrix m, RefreshKeyboardMatrix) => m,
        (KeyboardMatrix m, MatrixEdit edit) => Keyboard(m, edit),
        (AmbientSound, SetAmbientSound s) when s.Level is >= 1 and <= 20 => new AmbientSound(s.Level, s.VoiceFocus),
        (GameAudio a, SetInzoneMicrophone m) when m.EndpointId == a.MicrophoneId &&
            (m.Gain != null || m.Muted != null) && m.Gain is null or >= 0 and <= 100
            => a with { Gain = m.Gain ?? a.Gain, Muted = m.Muted ?? a.Muted },
        (GameAudio a, SetEqProfile p) when Valid(p.Profile) => a with { Selected = p.Profile, ExportJson = null },
        (GameAudio a, ExportEqProfile) => a with { ExportJson = JsonSerializer.Serialize(a.Selected) },
        (GameAudio a, ImportEqProfile p) => Import(a, p.Json),
        (GameAudio a, SaveInzoneGameRule p) when !string.IsNullOrWhiteSpace(p.Rule.ProcessName) =>
            a with { Rules = [.. a.Rules.Where(x => x.ProcessName != p.Rule.ProcessName), .. p.Remove ? Array.Empty<GameProfile>() : [p.Rule]] },
        (Lighting { Memory: { } memory } l, SetMemoryLight p) when p.Dimm is null or >= 1 and <= 4 &&
            p.Speed is null or <= 4 && p.Color <= 0xFFFFFF && Enum.IsDefined(p.Action) &&
            p.Action is not (MemoryAction.Read or MemoryAction.Retry) &&
            (p.Color == 0 || p.Action is MemoryAction.Static or MemoryAction.Breathing) &&
            (p.Speed == null || p.Action is MemoryAction.Breathing or MemoryAction.Rainbow or MemoryAction.ColorCycle) &&
            (p.Action != MemoryAction.Restore || p.Dimm == null) =>
            l with { Memory = Memory(memory, p) },
        (DeckControls deck, SetDeckBinding(var b, var remove)) when b.Index < deck.KeyCount && Enum.IsDefined(b.Operation)
            => deck with { Bindings = [.. deck.Bindings.Where(x => x.Index != b.Index), .. remove ? Array.Empty<DeckBinding>() : [b]] },
        (DisplayNetworkControl tv, ControlScreen c) => c.Action switch
        {
            ScreenAction.Volume when c.Input is >= 0 and <= 100 => tv with { Volume = c.Input },
            ScreenAction.Mute when c.Input is 0 or 1 => tv with { Muted = c.Input == 1 },
            ScreenAction.Hdmi when c.Input is >= 1 and <= 4 => tv with { Input = c.Input },
            ScreenAction.SwitchInput when tv.Inputs.Any(i => i.Id == c.Text) => tv with { Input = c.Text![^1] - '0' },
            ScreenAction.Wake or ScreenAction.On => tv with { Status = "Active" },
            ScreenAction.Off or ScreenAction.Standby or ScreenAction.Launch => tv with { Status = c.Text ?? c.Action.ToString() },
            ScreenAction.Refresh or ScreenAction.Toast => tv,
            _ => null
        },
        _ => null
    };

    private static bool Rate(int hz) => hz is 125 or 500 or 1000 or 2000 or 4000 or 8000;
    private static bool Valid(EqProfile? p) => p != null && !string.IsNullOrWhiteSpace(p.Name) &&
        Enum.IsDefined(p.Preset) && !p.Gains.IsDefault && p.Gains.Length == 10 && p.Gains.All(x => x is >= -12 and <= 12);
    private static GameAudio? Import(GameAudio a, string json)
    {
        try
        {
            var p = JsonSerializer.Deserialize<EqProfile>(json);
            return Valid(p) ? a with { Selected = p!, ExportJson = null } : null;
        }
        catch (JsonException) { return null; }
    }

    private static MemoryLights Memory(MemoryLights memory, SetMemoryLight edit)
    {
        var mode = edit.Action switch
        {
            MemoryAction.Breathing => "呼吸", MemoryAction.Rainbow => "彩虹", MemoryAction.ColorCycle => "色彩循环",
            MemoryAction.Off => "熄灯", _ => "静态"
        };
        var modules = memory.Modules.Select(d => edit.Action == MemoryAction.Restore ? new DimmLight(d.Dimm, "静态", 0x10B981, 2) :
            edit.Dimm != null && edit.Dimm != d.Dimm ? d : new DimmLight(d.Dimm, mode, edit.Color, edit.Speed ?? d.Speed)).ToImmutableArray();
        return memory with { Modules = modules, Mode = modules.All(x => x.Mode == modules[0].Mode) ? modules[0].Mode : "混合",
            Color = modules.All(x => x.Color == modules[0].Color) ? modules[0].Color : null };
    }

    private static KeyboardMatrix? Keyboard(KeyboardMatrix matrix, MatrixEdit patch)
    {
        static int Mask(int mask, byte i, bool enabled) => enabled ? mask | (1 << i) : mask & ~(1 << i);
        var touch = matrix.TouchBar;
        var lever = matrix.SideLever;
        if (patch is SetTouchBar { Mode: < 8 } t)
            return matrix with { TouchBar = t.Gesture is Swipe g && t.Target is ushort target
                ? touch with { SwipeBindings = touch.SwipeBindings.SetItem(g, target) }
                : t.Enabled is bool enable ? touch with { EnabledMask = Mask(touch.EnabledMask, t.Mode, enable) }
                : touch with { Mode = t.Mode } };
        if (patch is SetSideLever { Mode: < 8 } l)
            return matrix with { SideLever = l.Enabled is bool enable ? lever with { EnabledMask = Mask(lever.EnabledMask, l.Mode, enable) }
                : lever with { Mode = l.Mode } };
        if (patch is SetKeyboardEffect e && matrix.Effects.FirstOrDefault(b => b.Effect == e.Effect) is { } bank &&
            e.Color is null or <= 0xFFFFFF && e.Brightness is null or <= 100 && (e.Speed == null || bank.Speeds.Contains(e.Speed.Value)))
            return matrix with { CurrentEffect = e.Effect, Effects = matrix.Effects.Replace(bank, bank with
                { Color = e.Color ?? bank.Color, Brightness = e.Brightness ?? bank.Brightness, Speed = e.Speed ?? bank.Speed,
                    Direction = e.Direction ?? bank.Direction, AnalogLight = e.AnalogLight ?? bank.AnalogLight }) };
        foreach (var k in matrix.Keys)
        {
            MatrixKey? next = patch switch
            {
                SetKeyActuation a when a.KeyId == k.KeyId && a.Mm is >= .1m and <= 3.5m => k with { ActuationMm = a.Mm },
                SetKeyDeadzone z when z.KeyId == k.KeyId && z.TopMm is >= 0 and <= .5m && z.BottomMm is >= 0 and <= .5m
                    => k with { TopDeadzoneMm = SetKeyDeadzone.Step(z.TopMm), BottomDeadzoneMm = SetKeyDeadzone.Step(z.BottomMm) },
                SetKeyRapidTrigger r when r.KeyId == k.KeyId && r.PressMm is >= .01m and <= 2.5m && r.ReleaseMm is >= .01m and <= 2.5m
                    => k with { RapidPressMm = r.PressMm, RapidReleaseMm = r.ReleaseMm, RapidEnabled = r.Enabled,
                        Independent = r.Independent, ContinuousRt = r.Continuous },
                SetKeyBinding b when b.KeyId == k.KeyId && (!b.Fn || k.FnAssignable)
                    => b.Fn ? k with { FnKey = b.Target } : k with { NormalKey = b.Target },
                _ => null
            };
            if (next != null) return matrix with { Keys = matrix.Keys.Replace(k, next) };
        }
        return null;
    }
}
