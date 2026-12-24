using UniHub.Shared;

namespace UniHub.UI;

internal sealed class DeviceReads
{
    enum Phase { Reading, Failed }
    readonly Dictionary<string, Phase> states = [];
    public bool Busy(string id) => states.TryGetValue(id, out var phase) && phase == Phase.Reading;
    public bool Failed(string id) => states.GetValueOrDefault(id) == Phase.Failed;
    public bool AnyBusy => states.ContainsValue(Phase.Reading);
    public void Start(string id) => states[id] = Phase.Reading;
    public void Finish(string id, bool success)
    {
        if (success) states.Remove(id);
        else states[id] = Phase.Failed;
    }
}

internal readonly record struct FaultSource(string Device, CapabilityId Capability, byte? Code)
{
    public static FaultSource Of(RetryRead retry) => new(retry.DeviceId, retry.Capability, retry.Code);
    public static FaultSource Of(Write write) => new(write.DeviceId, write.Change.Id, write.Change switch
    {
        SetVcp v => v.Code, SetDisplayTuning t => (byte)t.Field, SetDisplayPicturePreset => DisplayMenu.Preset, SetDisplaySizeMode => DisplayMenu.Size, _ => null
    });
}

// Capture the originating view at enqueue time, including work that waits behind another device.
internal sealed class FeedbackScope
{
    readonly AsyncLocal<int?> origin = new();
    int view;
    public bool Visible => origin.Value == null || origin.Value == view;
    public void Navigate() => view++;
    public Func<Task> Capture(Func<Task> work)
    {
        int captured = origin.Value ?? view;
        return async () =>
        {
            origin.Value = captured;
            await work();
        };
    }

    public static int Evict(IReadOnlyList<bool> sticky)
    {
        // The last item is the feedback for the action the user just took.
        for (int i = 0; i < sticky.Count - 1; i++) if (!sticky[i]) return i;
        return 0;
    }
}
