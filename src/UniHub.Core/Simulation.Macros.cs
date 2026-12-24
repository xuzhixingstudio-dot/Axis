using System.Text;
using UniHub.Shared;

namespace UniHub.Core;

public sealed partial class HubEngine
{
    // Sandbox storage only. No timers, key dispatch or emulation of playback.
    private Reply MacroOperation(string id, WriteMacroSlot? write)
    {
        if (!state.Devices.TryGetValue(id, out var device) || device.OnboardMacroBank is not { } bank ||
            bank.DeviceId != id || !bank.Capabilities.Available) return Result(Outcome.NotFound);
        if (!device.Connected) return Result(Outcome.Disconnected);
        if (device.Handle != HandleState.Acquired) return Result(Outcome.Locked);
        if (write is null) return Result();
        if (bank.ReadOnlyReason != null || bank.LastSyncedUtc != write.ExpectedSyncUtc) return Result(Outcome.Locked);
        if (!write.Confirmed) return Result(Outcome.ConfirmationRequired);
        if (!bank.Capabilities.Accepts(write.SlotIndex, write.Steps, write.RepeatMode) ||
            write.SlotIndex >= bank.Slots.Length) return Result(Outcome.Invalid);
        var slot = bank.Slots[write.SlotIndex];
        int bytes = 1 + write.Steps.Sum(s => s.Text is string text ? Encoding.UTF8.GetByteCount(text) : 3);
        int used = bank.UsedBytes - slot.EstimatedBytes + bytes;
        if (used > bank.Capabilities.MaxTotalBytes) return Result(Outcome.Invalid);
        var target = slot with { Steps = write.Steps, RepeatMode = write.RepeatMode, EstimatedBytes = bytes };
        if (!mismatches.Remove((id, CapabilityId.OnboardMacros, null)))
        {
            var now = clock.GetUtcNow();
            Store(device with { OnboardMacroBank = bank with
            {
                Slots = bank.Slots.SetItem(write.SlotIndex, target), UsedBytes = used,
                LastSyncedUtc = now > bank.LastSyncedUtc ? now : bank.LastSyncedUtc.AddTicks(1)
            } });
        }
        var actual = state.Devices[id].OnboardMacroBank!.Slots[write.SlotIndex];
        return Result(actual.RepeatMode == target.RepeatMode && actual.Steps.SequenceEqual(target.Steps)
            ? Outcome.Applied : Outcome.ReadbackMismatch);
    }
}
