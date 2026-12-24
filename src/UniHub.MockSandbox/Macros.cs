using System.Collections.Immutable;
using UniHub.Shared;
using Kind = UniHub.Shared.OnboardMacroStepKind;

namespace UniHub.MockSandbox;

internal static partial class Catalog
{
    private static Device WithMacroBank(Device device)
    {
        if (device.Category is not (DeviceCategory.Pointer or DeviceCategory.Keyboard)) return device;
        bool combo = device.Category == DeviceCategory.Pointer;
        var caps = new OnboardMacroCapabilities(!combo, combo, combo ? 2 : 8, combo ? 64 : 1024, combo ? 9 : 128,
            combo ? [Kind.KeyDown, Kind.KeyTap, Kind.KeyUp] : [Kind.KeyDown, Kind.KeyTap, Kind.KeyUp, Kind.DelayMs, Kind.Text],
            [OnboardMacroRepeatMode.Once],
            NotesZh: combo ? "模拟板载内存 · 退出后重置。按键映射支持 8 位修饰组合键，可分别选择左右 Ctrl、Shift、Alt、Win。此型号的官方板载配置未开放多步序列宏。" : "模拟板载内存 · 退出后重置",
            NotesEn: combo ? "Simulated storage resets on exit. Button mappings support 8-bit shortcuts with left and right Ctrl, Shift, Alt and Win. The official onboard profile does not expose multi-step macros." : "Simulated onboard storage · Resets on exit");
        var slots = ImmutableArray.CreateBuilder<OnboardMacroSlot>(caps.MaxSlots);
        for (int i = 0; i < caps.MaxSlots; i++)
        {
            ImmutableArray<OnboardMacroStep> steps = i switch
            {
                0 => [new(Kind.KeyDown, 224, "Ctrl"), new(Kind.KeyTap, 22, "S"), new(Kind.KeyUp, 224, "Ctrl")],
                1 when !combo => [new(Kind.Text, Text: "Hello"), new(Kind.DelayMs, DelayMs: 100), new(Kind.KeyTap, 40, "Enter")],
                _ => []
            };
            slots.Add(new(i, $"M{i:00}", steps, OnboardMacroRepeatMode.Once, 1 + steps.Sum(s => s.Text?.Length ?? 3),
                combo ? [$"B{i + 4}"] : i < 2 ? [$"Fn + F{i + 1}"] : []));
        }
        return device with { OnboardMacroBank = new(device.Id, caps, slots.ToImmutable(), slots.Sum(s => s.EstimatedBytes), DateTimeOffset.UnixEpoch) };
    }
}
