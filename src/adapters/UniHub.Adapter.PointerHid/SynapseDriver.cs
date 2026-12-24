using UniHub.Shared;

namespace UniHub.Adapter.PointerHid;

public sealed partial class Driver
{
    public ViperLink? ActiveLink
    {
        get
        {
            lock (Gate) return session is null ? null :
                endpoints.Single(e => e.Interface == 3 && Probe.Matches(e)).Pid == 0xE5 ? ViperLink.Wired : ViperLink.Wireless;
        }
    }

    public Outcome WritePolling(ViperLink link, int hz)
    {
        lock (Gate) return ActiveLink == link ? Write(new(hz)) : Outcome.Locked;
    }

    public Outcome SelectStage(int index)
    {
        lock (Gate) return Stages is { } table ? WriteStages(table with { ActiveIndex = index }) : Outcome.Locked;
    }

    // Explicit diagnostics, never part of periodic polling. Use the same handle as Pull.
    public ReceiverStatus? ReadReceiver()
    {
        lock (Gate)
        {
            if (session is not { UseV4Reports: true } || ActiveLink != ViperLink.Wireless) return null;
            try
            {
                var receiver = session.ReadReceiver();
                if (receiver.Connected == false && (Stages != null || Current != null)) Release();
                else Receiver = receiver;
                return receiver;
            }
            catch { Release(); throw; }
        }
    }

    private bool Ready => session is { UseV4Reports: true, TimedOut: false } && Stages != null &&
        Current != null && Readings.All(r => r.Status == 2);

    private SynapseSettings? baseline;
    // Only the edited field comes from the new GET. All untouched fields retain the displayed snapshot.
    public SynapseSettings? LastEdit { get; private set; }
    public SynapseSettings? ReadSynapse()
    {
        lock (Gate)
        {
            baseline = null;
            if (!Ready) return null;
            try
            {
                var snapshot = session!.ReadSettings();
                if (session.TimedOut) Release();
                else baseline = snapshot;
                return snapshot;
            }
            catch { Release(); throw; }
        }
    }

    // The displayed snapshot is a comparison value only. ApplySynapse always rechecks
    // the active profile and target bytes on the current handle, including after Poll.
    private Outcome EditDisplayed(SynapseSettings displayed, Func<Outcome> edit)
    {
        lock (Gate)
        {
            LastEdit = null;
            if (!Ready) return Outcome.Locked;
            baseline = displayed;
            try { return edit(); }
            finally { baseline = null; }
        }
    }

    public Outcome WriteRotation(SynapseSettings displayed, MouseRotation target) =>
        EditDisplayed(displayed, () => WriteRotation(target));

    public Outcome WriteTracking(SynapseSettings displayed, Tracking target) =>
        EditDisplayed(displayed, () => WriteTracking(target));

    public Outcome WriteSensitivity(SynapseSettings displayed, DynamicSensitivity target) =>
        EditDisplayed(displayed, () => WriteSensitivity(target));

    public Outcome WriteButton(SynapseSettings displayed, ButtonSlot slot, ButtonBinding target) =>
        EditDisplayed(displayed, () => WriteButton(slot, target));

    public Outcome WriteRotation(MouseRotation target)
    {
        lock (Gate) return ApplySynapse(baseline?.Rotation, target, () => session!.ReadRotation(),
            () => [SynapseCodec.EncodeRotation(target)], (s, actual) => s with { Rotation = actual });
    }

    public Outcome WriteTracking(Tracking target)
    {
        lock (Gate)
        {
            if (baseline?.Tracking is not { } original) return Outcome.Locked;
            // Inactive fields are not transmitted. Do not acknowledge edits that the device cannot store.
            if (!target.Enabled && target != (original with { Enabled = false }) ||
                !target.Asymmetric && (target.Lift != original.Lift || target.Landing != original.Landing))
                return Outcome.Invalid;
            return ApplySynapse<Tracking?>(original, target, () => session!.ReadTracking(),
                () => SynapseCodec.EncodeTracking(target), (s, actual) => s with { Tracking = actual });
        }
    }

    public Outcome WriteSensitivity(DynamicSensitivity target)
    {
        lock (Gate)
        {
            if (baseline?.Sensitivity == null) return Outcome.Locked;
            if (target.Samples.IsDefault || ((!target.Enabled || target.Mode != SensitivityMode.Custom) &&
                !target.Samples.IsEmpty) || (!target.Enabled && target.Mode != baseline?.Sensitivity?.Mode))
                return Outcome.Invalid;
            return ApplySynapse(baseline?.Sensitivity, target, () => session!.ReadSensitivity(),
                () => SynapseCodec.EncodeSensitivity(target), (s, actual) => s with { Sensitivity = actual },
                (a, b) => a != null && b != null && a.Enabled == b.Enabled && a.Mode == b.Mode &&
                    a.Samples.SequenceEqual(b.Samples));
        }
    }

    public Outcome WriteButton(ButtonSlot slot, ButtonBinding target)
    {
        lock (Gate)
        {
            if (baseline == null || !baseline.Buttons.TryGetValue(slot, out var previous)) return Outcome.Locked;
            // Never remove the last primary click. Recheck the alternative on this handle before SET.
            var click = new ButtonBinding(BindingKind.Mouse, (int)ViperButton.Left);
            if (slot.Layer == ButtonLayer.Standard && previous == click && target != click)
            {
                var alternate = baseline.Buttons.FirstOrDefault(p => p.Key.Layer == ButtonLayer.Standard &&
                    p.Key != slot && p.Value == click);
                if (alternate.Value != click) return Outcome.Locked;
                try
                {
                    if (session!.ReadButton(alternate.Key) != click)
                    {
                        if (session.TimedOut) Release();
                        return Outcome.Locked;
                    }
                }
                catch { Release(); throw; }
            }
            return ApplySynapse<ButtonBinding?>(previous, target, () => session!.ReadButton(slot),
                () => [ButtonCodec.Encode(slot, target)], (s, actual) => s with
                {
                    Buttons = actual is { } value ? s.Buttons.SetItem(slot, value) : s.Buttons.Remove(slot)
                });
        }
    }

    // A settings snapshot authorizes one explicit edit. Refresh after every attempt, including partial
    // multi-row failures. No pending values are replayed by Poll or by reconnecting.
    private Outcome ApplySynapse<T>(T previous, T target, Func<T> read, Func<byte[][]> encode,
        Func<SynapseSettings, T, SynapseSettings> update, Func<T, T, bool>? same = null)
    {
        LastEdit = null;
        if (!Ready || previous is null || baseline is not { Profiles: { Maximum: 1, Active: 1 } } shown) return Outcome.Locked;
        same ??= EqualityComparer<T>.Default.Equals;
        byte[][] rows;
        try { rows = encode(); }
        catch (ArgumentOutOfRangeException) { return Outcome.Invalid; }
        baseline = null;
        try
        {
            if (session!.Inventory() is not { Maximum: 1, Active: 1 }) return Outcome.Locked;
            var before = read();
            if (!same(previous, before)) return Outcome.Locked;
            if (same(before, target))
            {
                LastEdit = update(shown, before);
                return Outcome.Applied;
            }
            bool acknowledged = session.WriteRows(rows);
            if (session.TimedOut) return Outcome.ReadbackMismatch;
            var actual = read();
            LastEdit = update(shown, actual);
            return acknowledged && same(target, actual) ? Outcome.Applied : Outcome.ReadbackMismatch;
        }
        catch { Release(); throw; }
        finally { if (session?.TimedOut == true) Release(); }
    }
}
