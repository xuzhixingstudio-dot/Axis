using UniHub.Shared;

namespace UniHub.UI;

// The canvas and the inspector keep the same object (including its points list) across pulls.
internal sealed class FanDrafts
{
    readonly Dictionary<(string Device, int Index), FanDraft> drafts = [];

    internal static string[] Sources(Device d) => d.Category == DeviceCategory.Gpu ? ["GPU"] :
        d.Find<FanCurve>()?.TemperatureSources is { IsDefaultOrEmpty: false } s ? [.. s] : ["CPU Tctl", "GPU", "VRM MOS", "PCH"];

    public FanDraft For(Device d, int index, FanChannel channel)
    {
        if (!drafts.TryGetValue((d.Id, index), out var draft))
            drafts[(d.Id, index)] = draft = new(d, channel);
        return draft;
    }

    public void Observe(HubSnapshot snapshot)
    {
        foreach (var ((id, index), draft) in drafts)
            if (snapshot.Devices.TryGetValue(id, out var device) && device.Find<FanCurve>()?.Channels.ElementAtOrDefault(index) is { } channel)
                draft.Observe(device, channel);
    }
}

internal sealed class FanDraft
{
    sealed record Settings(string Source, FanTiming Timing, FanPoint[] Points);
    Settings baseline;
    public List<FanPoint> Points { get; } = [];
    public string Source { get; set; }
    public FanTiming Timing { get; set; }
    public bool Dirty => Source != baseline.Source || Timing != baseline.Timing || !Points.SequenceEqual(baseline.Points);
    public (bool Apply, bool Reset) Buttons(bool editable, bool following) => (editable && (Dirty || !following), Dirty);
    public event Action? Changed;
    public void Touch() => Changed?.Invoke();

    public FanDraft(Device device, FanChannel channel)
    {
        baseline = Read(device, channel);
        Source = baseline.Source;
        Timing = baseline.Timing;
        Points.AddRange(baseline.Points);
    }

    static Settings Read(Device d, FanChannel channel)
    {
        var sources = FanDrafts.Sources(d);
        var source = sources.Contains(channel.Source) ? channel.Source : sources.Contains("CPU Tctl") ? "CPU Tctl" : sources[0];
        int floor = channel.ZeroForbidden ? Math.Max(40, channel.MinimumDuty) : channel.MinimumDuty;
        return new(source, channel.Timing ?? new(), channel.Curve.IsDefaultOrEmpty || channel.Curve.Any(p => p.Celsius is < 30 or > 90)
            ? [new(35, floor), new(55, 55), new(72, 80), new(85, 100)] : [.. channel.Curve]);
    }

    public void Observe(Device device, FanChannel channel)
    {
        var next = Read(device, channel);
        if (next.Source == baseline.Source && next.Timing == baseline.Timing && next.Points.SequenceEqual(baseline.Points)) return;
        bool keepEdits = Dirty;
        baseline = next;
        if (keepEdits) Touch();
        else Reset();
    }

    public void Reset()
    {
        Points.Clear();
        Points.AddRange(baseline.Points);
        Source = baseline.Source;
        Timing = baseline.Timing;
        Touch();
    }

    public FollowTemperature Request(int index, bool gpu) => new(index, Source) { Points = [.. Points], Timing = gpu ? null : Timing };
}
