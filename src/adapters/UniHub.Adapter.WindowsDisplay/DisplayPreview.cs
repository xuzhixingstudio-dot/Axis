using System.Runtime.Versioning;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.WindowsDisplay;

public sealed class DisplayPreview : IDisplayPreview
{
    private readonly Func<DisplayTopology> read;
    private readonly Action<Layout> apply;
    private readonly DisplayTransaction<Action> transaction;

    [SupportedOSPlatform("windows")]
    public DisplayPreview() : this(() => Codec.Topology(DisplayConfig.Read()), DisplayConfig.Apply,
        DisplayConfig.CaptureRestore, TimeProvider.System) { }

    // Native restoration carries paths, positions and modes which Shared.Layout cannot represent.
    public DisplayPreview(Func<DisplayTopology> read, Action<Layout> apply, Func<Action> captureRestore, TimeProvider clock)
    {
        this.read = read;
        this.apply = apply;
        transaction = new(captureRestore, action => action(), clock);
    }

    public DisplayTopology Read() => read();
    public DateTimeOffset? Deadline => transaction.Deadline;
    public bool RollbackFailed => transaction.RollbackError != null;

    public void Preview(Layout layout) => transaction.Preview(() =>
    {
        apply(layout);
        var actual = read().Layout;
        if (actual.Primary != layout.Primary || actual.Screens.Count != layout.Screens.Count ||
            layout.Screens.Any(kv => actual.Screens.GetValueOrDefault(kv.Key) != kv.Value))
            throw new IOException("显示布局或 HDR 回读不一致。");
    });

    public bool Confirm() => transaction.Confirm();
    public void Rollback() => transaction.Rollback();
    public void Dispose() => transaction.Dispose();
}
