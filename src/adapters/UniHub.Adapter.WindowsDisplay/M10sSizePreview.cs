using System.Runtime.Versioning;

namespace UniHub.Adapter.WindowsDisplay;

// 0xFF re-enumerates the display. Never route it through ordinary SetVcp or a saved scene.
public sealed class M10sSizePreview : UniHub.Transport.ISizePreview
{
    private sealed record Size(int Mode);
    private readonly DisplayTransaction<Size> transaction;

    [SupportedOSPlatform("windows")]
    public M10sSizePreview(string id) : this(() => PhysicalMonitor.ReadSize(id),
        mode => PhysicalMonitor.ChangeSize(id, mode), TimeProvider.System, mode => PhysicalMonitor.VerifySize(id, mode)) { }

    internal M10sSizePreview(Func<int> read, Action<int> change, TimeProvider clock, Action<int>? verify = null)
    {
        Size Capture()
        {
            int first = read();
            if (first is not (0 or 1) || read() != first)
                throw new IOException("24.5 英寸模式基线不稳定或未验证。");
            return new(first);
        }

        Size Baseline()
        {
            var before = Capture();
            verify?.Invoke(before.Mode);
            return before;
        }

        void Apply(Size target)
        {
            var actual = Capture();
            if (actual != target)
            {
                change(target.Mode);
                actual = Capture();
            }
            if (actual != target)
                throw new IOException($"24.5 英寸模式回读不一致，目标 {target.Mode}，实际 {actual.Mode}。");
            verify?.Invoke(target.Mode);
        }

        transaction = new(Baseline, Apply, clock);
    }

    public DateTimeOffset? Deadline => transaction.Deadline;
    public Exception? RollbackError => transaction.RollbackError;
    public void PreviewCentered(bool enabled) => transaction.Preview(new(enabled ? 1 : 0));
    public bool Confirm() => transaction.Confirm();
    public void Rollback() => transaction.Rollback();
    public void Dispose() => transaction.Dispose();
}
