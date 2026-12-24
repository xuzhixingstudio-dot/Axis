using UniHub.Shared;

namespace UniHub.Adapter.WindowsAudio;

// The host supplies fresh reads and verified writes. This model never opens another adapter
// and never treats a saved profile as a live APO baseline.
public sealed record InzoneGameSettings(int? PictureMode = null, InzoneProfile? Audio = null,
    AncMode? Anc = null, int? GameChat = null)
{
    internal bool Empty => PictureMode == null && Audio == null && Anc == null && GameChat == null;

    internal InzoneGameSettings Select(InzoneGameSettings mask) => new(
        mask.PictureMode.HasValue ? PictureMode : null, mask.Audio != null ? Audio : null,
        mask.Anc.HasValue ? Anc : null, mask.GameChat.HasValue ? GameChat : null);

    internal bool Covers(InzoneGameSettings target) =>
        (!target.PictureMode.HasValue || PictureMode.HasValue) && (target.Audio == null || Audio != null) &&
        (!target.Anc.HasValue || Anc.HasValue) && (!target.GameChat.HasValue || GameChat.HasValue);
}

public sealed record InzoneGameRule(string ProcessName, InzoneGameSettings Target);

public sealed class InzoneGameSession(Func<InzoneGameSettings> read, Func<InzoneGameSettings, Outcome> applyVerified)
{
    private InzoneGameRule? active;
    private InzoneGameSettings? baseline;
    private readonly Lock gate = new();

    private bool needsRecovery;
    private static string Name(string process)
    {
        string file = Path.GetFileName(process);
        return file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
    }

    public Outcome Observe(string? foreground, IEnumerable<InzoneGameRule> rules)
    {
        lock (gate)
        {
            if (needsRecovery) return Outcome.Locked;
            var rule = string.IsNullOrWhiteSpace(foreground) ? null : rules.FirstOrDefault(r =>
                string.Equals(Name(r.ProcessName), Name(foreground), StringComparison.OrdinalIgnoreCase));
            if (rule != null && active != null && string.Equals(active.ProcessName, rule.ProcessName,
                StringComparison.OrdinalIgnoreCase)) return Outcome.Applied;
            var restored = Restore();
            if (restored != Outcome.Applied || rule == null) return restored;
            var target = rule.Target;
            if (target.Empty || target.GameChat is < 0 or > 100 ||
                target.Anc is AncMode mode && !Enum.IsDefined(mode)) return Outcome.Invalid;
            var before = read().Select(target);
            if (!before.Covers(target)) return Outcome.Locked;
            baseline = before;
            Outcome result;
            try { result = applyVerified(target); }
            catch
            {
                try { Restore(); }
                finally { needsRecovery = true; }
                throw;
            }
            if (result == Outcome.Applied) active = rule;
            else
            {
                needsRecovery = true;
                if (result is Outcome.ReadbackMismatch or Outcome.Partial)
                {
                    if (Restore() != Outcome.Applied) return Outcome.Partial;
                    needsRecovery = true;
                }
                else baseline = null;
            }
            return result;
        }
    }

    public Outcome Restore()
    {
        lock (gate)
        {
            active = null;
            needsRecovery = baseline != null;
            if (baseline == null) return Outcome.Applied;
            var result = applyVerified(baseline);
            if (result == Outcome.Applied)
            {
                baseline = null;
                needsRecovery = false;
            }
            return result;
        }
    }
}
