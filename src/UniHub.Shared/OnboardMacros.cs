using System.Collections.Immutable;

namespace UniHub.Shared;

public enum OnboardMacroStepKind
{
    KeyDown, KeyUp, KeyTap, DelayMs, MouseButtonDown, MouseButtonUp, MouseButtonClick, Text
}
public enum OnboardMacroRepeatMode { Once, WhileHeld, Toggle }

// Keyboard usages are from page 0x07. KeyLabel is display metadata, never an instruction.
public sealed record OnboardMacroStep(OnboardMacroStepKind Kind, ushort HidUsage = 0, string? KeyLabel = null,
    int MouseButton = 0, int DelayMs = 0, string? Text = null);

public sealed record OnboardMacroSlot(int SlotIndex, string Name, ImmutableArray<OnboardMacroStep> Steps,
    OnboardMacroRepeatMode RepeatMode, int EstimatedBytes, ImmutableArray<string> AssignedTargets)
{
    public bool IsEmpty => Steps.IsEmpty;
}

public sealed record OnboardMacroCapabilities(bool Supported, bool SupportsComboOnly, int MaxSlots,
    int MaxTotalBytes, int MaxStepsPerSlot, ImmutableArray<OnboardMacroStepKind> SupportedStepKinds,
    ImmutableArray<OnboardMacroRepeatMode> SupportedRepeatModes, bool HardwarePlaybackOnly = true,
    string NotesZh = "", string NotesEn = "")
{
    public bool Available => (Supported || SupportsComboOnly) && HardwarePlaybackOnly && MaxSlots > 0 &&
        MaxStepsPerSlot > 0 && !SupportedStepKinds.IsDefaultOrEmpty && !SupportedRepeatModes.IsDefaultOrEmpty;

    // Only balanced sequences may leave the editor. Drivers still validate their own encoded size and usage set.
    public bool Accepts(int index, ImmutableArray<OnboardMacroStep> steps, OnboardMacroRepeatMode mode)
    {
        if (!Available || index < 0 || index >= MaxSlots || steps.IsDefault || steps.Length > MaxStepsPerSlot ||
            !Enum.IsDefined(mode) || !SupportedRepeatModes.Contains(mode)) return false;
        HashSet<ushort> keys = [];
        HashSet<int> buttons = [];
        bool tapped = false;
        foreach (var step in steps)
        {
            if (step is null || !SupportedStepKinds.Contains(step.Kind)) return false;
            if (SupportsComboOnly && (mode != OnboardMacroRepeatMode.Once || step.Kind switch
            {
                OnboardMacroStepKind.KeyDown => tapped || step.HidUsage is < 224 or > 231,
                OnboardMacroStepKind.KeyTap => tapped || step.HidUsage >= 224,
                OnboardMacroStepKind.KeyUp => !tapped,
                _ => true
            })) return false;
            if (step.Kind == OnboardMacroStepKind.KeyTap) tapped = true;
            bool key = step.HidUsage is >= 4 and <= 231 && step.KeyLabel?.Length is not > 64 &&
                step.MouseButton == 0 && step.DelayMs == 0 && step.Text is null;
            bool plain = step.HidUsage == 0 && step.KeyLabel is null;
            bool mouse = plain && step.MouseButton is >= 1 and <= 32 && step.DelayMs == 0 && step.Text is null;
            if (!(step.Kind switch
            {
                OnboardMacroStepKind.KeyDown => key && keys.Add(step.HidUsage),
                OnboardMacroStepKind.KeyUp => key && keys.Remove(step.HidUsage),
                OnboardMacroStepKind.KeyTap => key && !keys.Contains(step.HidUsage),
                OnboardMacroStepKind.MouseButtonDown => mouse && buttons.Add(step.MouseButton),
                OnboardMacroStepKind.MouseButtonUp => mouse && buttons.Remove(step.MouseButton),
                OnboardMacroStepKind.MouseButtonClick => mouse && !buttons.Contains(step.MouseButton),
                OnboardMacroStepKind.DelayMs => plain && step.MouseButton == 0 && step.DelayMs is > 0 and <= 60000 && step.Text is null,
                OnboardMacroStepKind.Text => plain && step.MouseButton == 0 && step.DelayMs == 0 &&
                    step.Text is { Length: > 0 and <= 65535 } text && !text.Contains('\0'),
                _ => false
            })) return false;
        }
        return keys.Count == 0 && buttons.Count == 0;
    }
}

public sealed record OnboardMacroBank(string DeviceId, OnboardMacroCapabilities Capabilities,
    ImmutableArray<OnboardMacroSlot> Slots, int UsedBytes, DateTimeOffset LastSyncedUtc, string? ReadOnlyReason = null);

// Commands cannot change assignment, storage limits, labels or playback policy.
public sealed record PullMacros(string DeviceId) : HubCommand;
public sealed record WriteMacroSlot(string DeviceId, int SlotIndex, ImmutableArray<OnboardMacroStep> Steps,
    OnboardMacroRepeatMode RepeatMode, DateTimeOffset ExpectedSyncUtc, bool Confirmed = false) : HubCommand;
