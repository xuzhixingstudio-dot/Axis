using UniHub.Shared;

namespace UniHub.Adapter.QmkVia;

public sealed record MacroResult(Outcome Outcome, OnboardMacroBank? Bank, bool CanRestore,
    int? Offset = null, byte? Target = null, byte? Actual = null);

public sealed partial class Driver
{
    private sealed record Backup(string DeviceId, BoardDefinition Definition, int Count, byte[] Original);
    private Backup? backup;
    private byte[]? macroImage;
    public OnboardMacroBank? Macros { get; private set; }
    public bool CanRestoreMacros => backup != null && backup.Definition == board && board.AllowMacros;

    private (int Count, byte[] Image) ReadImage()
    {
        int count = Ask(MacroCodec.Count())[0];
        int size = Codec.Word(Ask(MacroCodec.Size()));
        MacroCodec.Limits(version, count, size);
        var image = new byte[size];
        for (int offset = 0; offset < size; offset += Codec.BlockSize)
        {
            int n = Math.Min(Codec.BlockSize, size - offset);
            Ask(MacroCodec.Read(offset, n)).AsSpan(0, n).CopyTo(image.AsSpan(offset));
        }
        return (count, image);
    }

    private OnboardMacroBank Observe(string deviceId, int count, byte[] image)
    {
        var state = Current!;
        var slots = MacroCodec.Decode(version, count, image, board?.MacroDelay ?? MacroDelayEncoding.QmkDecimal);
        var labels = slots.Select(_ => new List<string>()).ToArray();
        int first = MacroCodec.Keycode(version, 0);
        for (int i = 0; i < state.Keycodes.Length; ++i)
        {
            int index = state.Keycodes[i] - first;
            if (index < 0 || index >= count) continue;
            int row = i / state.Columns;
            labels[index].Add($"L{row / state.Rows} R{row % state.Rows} C{i % state.Columns}");
        }
        macroImage = image;
        return Macros = new(deviceId, MacroCodec.Limits(version, count, image.Length),
            [.. slots.Select((s, i) => s with { AssignedTargets = [.. labels[i]] })],
            slots.Sum(s => s.EstimatedBytes), DateTimeOffset.UtcNow,
            board?.AllowMacros == true ? null : "ReadOnly");
    }

    public OnboardMacroBank PullMacros(string deviceId)
    {
        lock (gate)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
            if (Current == null) throw new InvalidOperationException("Pull the keyboard first.");
            try
            {
                var (count, image) = ReadImage();
                return Observe(deviceId, count, image);
            }
            catch { Close(); throw; }
        }
    }

    private MacroResult Result(Outcome outcome) => new(outcome, Macros, CanRestoreMacros);

    public MacroResult WriteMacroSlot(WriteMacroSlot command)
    {
        lock (gate)
        {
            if (board?.AllowMacros != true || Macros is not { } bank || bank.DeviceId != command.DeviceId ||
                bank.LastSyncedUtc != command.ExpectedSyncUtc || macroImage == null) return Result(Outcome.Locked);
            if (!command.Confirmed) return Result(Outcome.ConfirmationRequired);
            if (!bank.Capabilities.Accepts(command.SlotIndex, command.Steps, command.RepeatMode)) return Result(Outcome.Invalid);
            byte[] encoded;
            try { encoded = MacroCodec.Encode(version, command.Steps, board.MacroDelay); }
            catch (InvalidDataException) { return Result(Outcome.Invalid); }
            try
            {
                var (count, image) = ReadImage();
                if (count != bank.Slots.Length || !image.AsSpan().SequenceEqual(macroImage))
                {
                    Macros = null;
                    macroImage = null;
                    return Result(Outcome.Locked);
                }
                byte[] target;
                try { target = MacroCodec.Replace(image, bank.Slots, command.SlotIndex, encoded); }
                catch (InvalidDataException) { return Result(Outcome.Invalid); }
                if (target.AsSpan().SequenceEqual(image))
                {
                    Observe(command.DeviceId, count, image);
                    return Result(Outcome.Applied);
                }
                backup = new(command.DeviceId, board, count, image);
                return CommitImage(command.DeviceId, count, target);
            }
            catch { Close(); throw; }
        }
    }

    // The backup belongs to this driver/collection, even after a failed transfer and re-Pull.
    public MacroResult RestoreMacros(string deviceId, bool confirmed = false)
    {
        lock (gate)
        {
            if (!CanRestoreMacros || backup == null || deviceId != backup.DeviceId) return Result(Outcome.Locked);
            if (!confirmed) return Result(Outcome.ConfirmationRequired);
            try
            {
                var (count, image) = ReadImage();
                if (count != backup.Count || image.Length != backup.Original.Length) return Result(Outcome.Locked);
                var result = CommitImage(deviceId, count, backup.Original);
                if (result.Outcome != Outcome.Applied) return result;
                backup = null;
                return Result(Outcome.Applied);
            }
            catch { Close(); throw; }
        }
    }

    private MacroResult CommitImage(string deviceId, int count, byte[] target)
    {
        Macros = null;
        macroImage = null;
        MacroResult Mismatch(int offset, byte expected, byte actual) =>
            new(Outcome.ReadbackMismatch, null, CanRestoreMacros, offset, expected, actual);

        // The QMK MCU refuses to play an unfinished image while its final byte is nonzero.
        int last = target.Length - 1;
        Ask(MacroCodec.Write(last, [0xFF]));
        byte marker = Ask(MacroCodec.Read(last, 1))[0];
        if (marker != 0xFF) return Mismatch(last, 0xFF, marker);
        for (int offset = 0; offset < last; offset += Codec.BlockSize)
            Ask(MacroCodec.Write(offset, target.AsSpan(offset, Math.Min(Codec.BlockSize, last - offset))));
        for (int pass = 0; pass < 2; pass++)
        {
            if (pass == 1) Ask(MacroCodec.Write(last, [0]));
            var (actualCount, actual) = ReadImage();
            if (actualCount != count || actual.Length != target.Length)
                return Result(Outcome.ReadbackMismatch);
            for (int i = 0; i < actual.Length; i++)
            {
                byte expected = pass == 0 && i == last ? (byte)0xFF : target[i];
                if (expected != actual[i]) return Mismatch(i, expected, actual[i]);
            }
        }
        Observe(deviceId, count, target);
        return Result(Outcome.Applied);
    }
}
