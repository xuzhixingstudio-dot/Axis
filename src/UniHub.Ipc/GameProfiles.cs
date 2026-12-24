using UniHub.Shared;

namespace UniHub.Ipc;

public sealed partial class UnifiedLiveHubClient
{
    private string? lastProcess;
    private bool observedProcess, retryProfile;
    private readonly List<(Write Before, Write After)> gameUndo = [];

    private Patch? ProfileValue(Write write)
    {
        var device = current!.Devices.GetValueOrDefault(write.DeviceId);
        return write.Change switch
        {
            SetDisplayPicturePreset when device?.Find<DisplayDdc>()?.Items.GetValueOrDefault((byte)0xE0) is { } value
                && Enum.IsDefined((PicturePreset)value.Value) => new SetDisplayPicturePreset((PicturePreset)value.Value),
            SetAnc when device?.Find<Anc>() is { } anc => new SetAnc(anc.Mode),
            SetBalance when device?.Find<AudioBalance>() is { } mix => new SetBalance(mix.GameChat),
            SetEqProfile when device?.Find<GameAudio>() is { } audio => new SetEqProfile(audio.Selected),
            _ => null
        };
    }

    private static bool SameProfile(Patch actual, Patch expected) =>
        actual is SetEqProfile a && expected is SetEqProfile b
            ? a.Profile with { Gains = b.Profile.Gains } == b.Profile && a.Profile.Gains.SequenceEqual(b.Profile.Gains)
            : actual == expected;

    private async Task<bool> UndoProfile()
    {
        (Write Before, Write After)[] restore;
        lock (history) restore = gameUndo.ToArray();
        foreach (var entry in restore.Reverse())
        {
            var (before, after) = entry;
            var operation = Operation(after);
            await operation.WaitAsync().ConfigureAwait(false);
            try
            {
                lock (history) if (!gameUndo.Contains(entry)) continue;
                var device = current!.Devices.GetValueOrDefault(after.DeviceId);
                if (device is not { Connected: true, Handle: HandleState.Acquired } ||
                    device.Capabilities.GetValueOrDefault(after.Change.Id) is not { Access: Access.ReadWrite, Health: Health.Healthy } ||
                    ProfileValue(after) is not { } actual) continue;
                if (SameProfile(actual, after.Change))
                {
                    var reply = await Dispatch(before).ConfigureAwait(false);
                    if (!reply.Success || ProfileValue(before) is not { } restored ||
                        !SameProfile(restored, before.Change)) continue;
                }
                lock (history) gameUndo.Remove(entry);
            }
            finally { operation.Release(); }
        }
        lock (history) return gameUndo.Count == 0;
    }

    private HubSnapshot ProfileWarning(string text)
    {
        lock (publish) return current = current! with { Live = current.Live! with
            { Unavailable = current.Live!.Unavailable.Add(text) } };
    }

    private async Task<HubSnapshot> FollowProfile(string? process)
    {
        if (local.Frozen) return current!;
        bool first = !observedProcess;
        observedProcess = true;
        if (current!.GlobalMaintenance || current.DisplayConfirmationDeadline != null ||
            !retryProfile && string.Equals(lastProcess, process, StringComparison.OrdinalIgnoreCase)) return current;
        if (first) { lastProcess = process; return current; }
        retryProfile = !await UndoProfile().ConfigureAwait(false);
        if (local.Frozen) return current;
        if (retryProfile) return ProfileWarning("游戏配置未完整恢复，等待重试");
        lastProcess = process;
        var rule = current.Devices.GetValueOrDefault("audio")?.Find<GameAudio>()?.Rules.FirstOrDefault(r =>
            string.Equals(process, r.ProcessName, StringComparison.OrdinalIgnoreCase));
        if (rule == null) return current;
        var changes = new List<Write>();
        if (rule.Picture is { } picture)
        {
            var monitors = current.Devices.Values.Where(d => d.Find<DisplayDdc>()?.Items.ContainsKey(0xE0) == true).ToArray();
            if (monitors.Length != 1) return current;
            changes.Add(new(monitors[0].Id, new SetDisplayPicturePreset(picture)));
        }
        if (rule.Anc is { } anc) changes.Add(new("headset", new SetAnc(anc)));
        if (rule.GameChat is int mix) changes.Add(new("headset", new SetBalance(mix)));
        if (rule.Profile != null) changes.Add(new("audio", new SetEqProfile(rule.Profile)));
        foreach (var write in changes)
        {
            var operation = Operation(write);
            await operation.WaitAsync().ConfigureAwait(false);
            try
            {
                var before = ProfileValue(write);
                if (before != null && SameProfile(before, write.Change)) continue;
                if (before != null && (await Dispatch(write).ConfigureAwait(false)).Success)
                {
                    lock (history) gameUndo.Add((new(write.DeviceId, before), write));
                    continue;
                }
            }
            finally { operation.Release(); }
            retryProfile = !await UndoProfile().ConfigureAwait(false);
            return ProfileWarning("游戏配置未完整应用，请核对设备回读");
        }
        return current;
    }
}
