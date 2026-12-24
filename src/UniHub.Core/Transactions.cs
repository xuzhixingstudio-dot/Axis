using System.Collections.Immutable;
using UniHub.Shared;

namespace UniHub.Core;

public sealed partial class HubEngine
{
    private sealed record Preview(string DeviceId, Layout? Confirmed, long Started, Vcp? Size = null);
    private static readonly TimeSpan DisplayTimeout = TimeSpan.FromSeconds(15);
    private Preview? preview;
    private ImmutableArray<Write> sceneUndo = [];
    private bool priorCompetitive;

    private void BeginPreview(string id, Layout before)
    {
        preview = new(id, preview?.Confirmed ?? before, clock.GetTimestamp());
        state = state with { DisplayConfirmationDeadline = clock.GetUtcNow() + DisplayTimeout };
        displayTimer.Change(DisplayTimeout, Timeout.InfiniteTimeSpan);
    }

    private void Expire()
    {
        lock (gate)
        {
            if (!disposed && preview != null && clock.GetElapsedTime(preview.Started) >= DisplayTimeout)
                Resolve(false);
        }
    }

    private Reply Resolve(bool confirm)
    {
        if (preview is null) return Result(Outcome.NotFound);
        if (!confirm)
        {
            // Discard only the provisional layout. Scene ownership and the original undo plan are independent.
            var device = state.Devices[preview.DeviceId];
            if (preview.Size is { } size)
            {
                var slot = device.Capabilities[CapabilityId.DisplayDdc];
                var monitor = (DisplayDdc)slot.Value;
                Store(device, slot with { Value = monitor with { Items = monitor.Items.SetItem(0xFF, size) } });
            }
            else
            {
                var slot = device.Capabilities[CapabilityId.DisplayTopology];
                var topology = (DisplayTopology)slot.Value;
                Store(device, slot with { Value = topology with { Layout = preview.Confirmed! } });
            }
        }
        displayTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        state = state with { DisplayConfirmationDeadline = null, SizePreviewDevice = null };
        preview = null;
        return Result();
    }

    private Reply StartScene(string id)
    {
        var scene = state.Scenes.FirstOrDefault(s => s.Id == id);
        if (scene == null) return Result(Outcome.NotFound);
        if (preview != null) return Result(Outcome.ConfirmationRequired);

        // Mock writes are private immutable state until the lock is released. On failure,
        // discard the staged changes but keep any fault discovered in the transaction.
        var original = state;
        foreach (var w in sceneUndo)
        {
            var outcome = Apply(w);
            if (outcome != Outcome.Applied) return Abort(original, w, outcome);
        }
        var before = state.Devices;
        foreach (var w in scene.Changes)
        {
            var outcome = Apply(w);
            if (outcome != Outcome.Applied) return Abort(original, w, outcome);
        }
        if (original.ActiveScene == null) priorCompetitive = original.Competitive;
        sceneUndo = RestorePlan.Between(before, state.Devices);
        state = state with { ActiveScene = id };
        return Competitive(scene.Competitive);
    }

    private Reply Abort(HubSnapshot original, Write failed, Outcome outcome)
    {
        if (preview != null) Resolve(false);
        state = original;
        if (outcome == Outcome.ReadbackMismatch) Degrade(failed);
        return Result(outcome);
    }

    private Reply EndScene()
    {
        if (state.ActiveScene == null) return Result(Outcome.NotFound);
        if (preview != null) Resolve(false);
        var original = state;
        foreach (var w in sceneUndo)
        {
            var outcome = Apply(w);
            if (outcome != Outcome.Applied) return Abort(original, w, outcome);
        }
        sceneUndo = [];
        state = state with { ActiveScene = null };
        return Competitive(priorCompetitive);
    }

    private Reply Restore()
    {
        if (preview != null) Resolve(false);
        var skipped = ImmutableArray.CreateBuilder<Write>();
        foreach (var w in RestorePlan.Between(baseline, state.Devices))
            if (Apply(w) != Outcome.Applied) skipped.Add(w);
        sceneUndo = [];
        state = state with { ActiveScene = null };
        Competitive(false);
        return new(skipped.Count == 0 ? Outcome.Applied : Outcome.Partial, state, skipped.ToImmutable());
    }
}
