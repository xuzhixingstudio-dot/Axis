using UniHub.Shared;
using Kind = UniHub.Shared.OnboardMacroStepKind;
using Mode = UniHub.Shared.OnboardMacroRepeatMode;

namespace UniHub.Adapter.QmkVia.Tests;

public sealed class MacroTests
{
    static readonly BoardDefinition Board = new(0xCAFE, 1, 12, 5, 16, AllowMacros: true);

    [Theory]
    [InlineData(9, 0x5F12, 16)]
    [InlineData(10, 0x5F12, 16)]
    [InlineData(11, 0x7702, 16)]
    [InlineData(12, 0x7700, 128)]
    public void VersionedTriggerRange(ushort version, ushort first, int length)
    {
        Assert.Equal(first, MacroCodec.Keycode(version, 0));
        Assert.Equal(first + length - 1, MacroCodec.Keycode(version, length - 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroCodec.Keycode(version, length));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroCodec.Keycode(version, -1));
    }

    [Theory]
    [InlineData(9, "02E0010403E0")]
    [InlineData(10, "02E0010403E0")]
    [InlineData(11, "0102E00101040103E0")]
    [InlineData(12, "0102E00101040103E0")]
    public void PressTapReleaseBetweenTextAndEmptySlots(ushort version, string hex)
    {
        var vector = Convert.FromHexString(hex);
        var slots = MacroCodec.Decode(version, 4, [65, 66, 0, .. vector, 0, 0, 67, 0, 0]);
        Assert.Equal("AB", slots[0].Steps.Single().Text);
        Assert.Equal(new[] { Kind.KeyDown, Kind.KeyTap, Kind.KeyUp }, slots[1].Steps.Select(s => s.Kind));
        Assert.Equal(new ushort[] { 224, 4, 224 }, slots[1].Steps.Select(s => s.HidUsage));
        Assert.Equal(vector, MacroCodec.Encode(version, slots[1].Steps));
        Assert.True(slots[2].IsEmpty);
        Assert.Equal(1, slots[2].EstimatedBytes);
        Assert.Equal("C", slots[3].Steps.Single().Text);
    }

    [Theory]
    [InlineData(11, 1, "0104317C")]
    [InlineData(12, 255, "01043235357C")]
    [InlineData(12, 10000, "0104393939397C0104317C")]
    public void QmkDecimalDelay(ushort version, int ms, string hex)
    {
        var data = MacroCodec.Encode(version, [new(Kind.DelayMs, DelayMs: ms)]);
        Assert.Equal(hex, Convert.ToHexString(data));
        Assert.Equal(ms, MacroCodec.Decode(version, 1, [.. data, 0])[0].Steps.Sum(s => s.DelayMs));
    }

    [Theory]
    [InlineData(1, "010401")]
    [InlineData(255, "0104FF")]
    [InlineData(256, "0104FF010401")]
    [InlineData(511, "0104FF0104FF010401")]
    public void CompactIsOptIn(int ms, string hex)
    {
        const MacroDelayEncoding compact = MacroDelayEncoding.SegmentedByte;
        var data = MacroCodec.Encode(12, [new(Kind.DelayMs, DelayMs: ms)], compact);
        Assert.Equal(hex, Convert.ToHexString(data));
        Assert.Equal(ms, MacroCodec.Decode(12, 1, [.. data, 0], compact)[0].Steps.Sum(s => s.DelayMs));
        Assert.Throws<InvalidDataException>(() => MacroCodec.Decode(12, 1, [.. data, 0]));
    }

    [Theory]
    [InlineData("0100")]
    [InlineData("010100")]
    [InlineData("010300")]
    [InlineData("01053000")]
    [InlineData("01047C00")]
    [InlineData("0104307C00")]
    [InlineData("010431323334357C00")]
    [InlineData("0104417C00")]
    [InlineData("410042")]
    [InlineData("FF00")]
    public void RejectCorruptBuffer(string hex) =>
        Assert.Throws<InvalidDataException>(() => MacroCodec.Decode(12, 1, Convert.FromHexString(hex)));

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(65535, 1)]
    [InlineData(65533, 3)]
    [InlineData(0, 0)]
    [InlineData(1, 29)]
    public void BoundReadAndWrite(int offset, int size)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroCodec.Read(offset, size));
        Assert.Throws<ArgumentOutOfRangeException>(() => MacroCodec.Write(offset, new byte[size]));
    }

    [Fact]
    public void CommandAndEchoGuards()
    {
        Assert.Equal(new byte[] { 14, 1, 2, 28 }, MacroCodec.Read(258, 28)[..4]);
        var write = MacroCodec.Write(261, [4, 0, 5]);
        Assert.Equal(new byte[] { 15, 1, 5, 3, 4, 0, 5 }, write[..7]);
        Assert.Throws<InvalidDataException>(() => Codec.Frame(write));
        var wrong = write.ToArray();
        wrong[5]++;
        Assert.Throws<InvalidDataException>(() => Codec.Decode(write, wrong, 12));
        wrong[3] = 29;
        Assert.Throws<InvalidDataException>(() => Codec.Report(wrong, 12, LightingKind.None));
        foreach (byte op in new byte[] { 10, 11, 16 })
        {
            wrong[0] = op;
            Assert.Throws<InvalidDataException>(() => Codec.Report(wrong, 12, LightingKind.None));
        }
    }

    [Fact]
    public void RejectNonAsciiZeroUnsupportedAndUnbalanced()
    {
        foreach (var step in new OnboardMacroStep[] { new(Kind.Text, Text: "你好"), new(Kind.Text, Text: "a\0b"),
            new(Kind.KeyTap, 0), new(Kind.KeyTap, 128), new(Kind.KeyDown, 4), new(Kind.KeyUp, 4),
            new(Kind.DelayMs, DelayMs: 0), new(Kind.MouseButtonClick, MouseButton: 1) })
            Assert.Throws<InvalidDataException>(() => MacroCodec.Encode(12, [step]));
        Assert.Throws<InvalidDataException>(() => MacroCodec.Encode(10, [new(Kind.DelayMs, DelayMs: 100)]));
    }

    static WriteMacroSlot Edit(Driver driver, string text = "Test") =>
        new("kbd", 1, [new(Kind.Text, Text: text)], Mode.Once, driver.Macros!.LastSyncedUtc, true);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 2)]
    [InlineData(129, 150)]
    public void UnknownCapacityNeverReadsOrWritesBlocks(byte count, int bytes)
    {
        var kb = new SimulatedKeyboard { SlotCount = count, Macros = new byte[bytes] };
        using var driver = kb.Connect();
        driver.Pull(Board);
        Assert.Throws<InvalidDataException>(() => driver.PullMacros("kbd"));
        Assert.Null(driver.Macros);
        Assert.DoesNotContain((byte)14, kb.Commands);
        Assert.DoesNotContain((byte)15, kb.Commands);
    }

    [Theory]
    [InlineData(9, 0x5F12, "02E0011603E0")]
    [InlineData(10, 0x5F12, "02E0011603E0")]
    [InlineData(11, 0x7702, "0102E00101160103E001043132337C")]
    [InlineData(12, 0x7700, "0102E00101160103E001043132337C")]
    public void FirmwareVersionDrivesAssignmentAndStoredBytes(byte version, ushort first, string hex)
    {
        var kb = new SimulatedKeyboard { Version = version };
        kb.Map[0] = (byte)(first >> 8);
        kb.Map[1] = (byte)first;
        kb.Map[2] = 0x77; // 7700 must not be interpreted as slot zero on v11.
        using var driver = kb.Connect();
        driver.Pull(Board with { Version = version });
        var bank = driver.PullMacros("kbd");
        Assert.Contains("L0 R0 C0", bank.Slots[0].AssignedTargets);
        Assert.Equal(version == 12, bank.Slots[0].AssignedTargets.Contains("L0 R0 C1"));
        var command = new WriteMacroSlot("kbd", 0, [new(Kind.KeyDown, 224), new(Kind.KeyTap, 22),
            new(Kind.KeyUp, 224), new(Kind.DelayMs, DelayMs: 123)], Mode.Once, bank.LastSyncedUtc, true);
        if (version < 11)
        {
            Assert.Equal(Outcome.Invalid, driver.WriteMacroSlot(command).Outcome);
            Assert.DoesNotContain((byte)15, kb.Commands);
            command = command with { Steps = command.Steps[..3] };
        }
        Assert.Equal(Outcome.Applied, driver.WriteMacroSlot(command).Outcome);
        Assert.Equal(hex, Convert.ToHexString(kb.Macros.AsSpan(0, hex.Length / 2)));
        var writes = kb.Sent.Where(p => p[0] == 15).ToArray();
        Assert.Equal(new byte[] { 15, 0, 57, 1, 255 }, writes[0][..5]);
        Assert.All(writes[1..^1], p => Assert.True(p[2] + p[3] <= 57));
        Assert.Equal(new byte[] { 15, 0, 57, 1, 0 }, writes[^1][..5]);
        Assert.Equal(new byte[] { 12, 13, 14, 14, 14 }, kb.Commands[^5..]);
    }

    [Fact]
    public void ReadAllSlotsAndAssignments()
    {
        var kb = new SimulatedKeyboard();
        kb.Map[0] = 0x77;
        kb.Map[1] = 1;
        kb.Macros[0] = 65;
        using var driver = kb.Connect();
        driver.Pull(Board);
        kb.Sent.Clear();
        var bank = driver.PullMacros("kbd");
        Assert.Equal(4, bank.UsedBytes);
        Assert.Equal("L0 R0 C0", Assert.Single(bank.Slots[1].AssignedTargets));
        Assert.Equal(new byte[] { 12, 13, 14, 14, 14 }, kb.Commands);
        Assert.Equal(new byte[] { 28, 28, 2 }, kb.Sent.Skip(2).Select(p => p[3]));
    }

    [Fact]
    public void BackupBeforeWriteThenVerifyMarkerAndBothFullReads()
    {
        var kb = new SimulatedKeyboard();
        new byte[] { 65, 0, 0, 66, 67, 0 }.CopyTo(kb.Macros, 0);
        kb.Macros[55] = 77;
        var original = kb.Macros.ToArray();
        using var driver = kb.Connect();
        driver.Pull(Board);
        driver.PullMacros("kbd");
        kb.Sent.Clear();
        var result = driver.WriteMacroSlot(Edit(driver, new string('x', 31)));
        Assert.Equal(Outcome.Applied, result.Outcome);
        Assert.Equal("BC", result.Bank!.Slots[2].Steps.Single().Text);
        Assert.Equal(77, kb.Macros[55]);
        Assert.Equal(new byte[] { 12, 13, 14, 14, 14, 15, 14, 15, 15, 15, 12, 13, 14, 14, 14, 15, 12, 13, 14, 14, 14 }, kb.Commands);
        Assert.Equal(255, kb.Sent[5][4]);
        Assert.Equal(0, kb.Sent[15][4]);
        Assert.Equal(Outcome.ConfirmationRequired, driver.RestoreMacros("kbd").Outcome);
        Assert.Equal(Outcome.Locked, driver.RestoreMacros("other", true).Outcome);
        Assert.Equal(Outcome.Applied, driver.RestoreMacros("kbd", true).Outcome);
        Assert.Equal(original, kb.Macros);
        Assert.False(driver.CanRestoreMacros);
    }

    [Theory]
    [InlineData(true, false, false, 57)]
    [InlineData(false, true, false, 0)]
    [InlineData(false, false, true, 56)]
    public void IgnoredMarkerCorruptWriteOrBadFinalReadKeepsOriginal(bool ignore, bool corrupt, bool final, int offset)
    {
        var kb = new SimulatedKeyboard { IgnoreWrites = ignore, CorruptMacroData = corrupt, CorruptAfterCommit = final };
        kb.Macros[0] = 65;
        var original = kb.Macros.ToArray();
        using var driver = kb.Connect();
        driver.Pull(Board);
        driver.PullMacros("kbd");
        var command = Edit(driver);
        var result = driver.WriteMacroSlot(command);
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(offset, result.Offset);
        Assert.NotEqual(result.Target, result.Actual);
        Assert.True(result.CanRestore);
        Assert.Equal(Outcome.Locked, driver.WriteMacroSlot(command).Outcome);
        if (corrupt) Assert.Equal(255, kb.Macros[^1]);
        kb.IgnoreWrites = kb.CorruptMacroData = kb.CorruptAfterCommit = false;
        Assert.Equal(Outcome.Applied, driver.RestoreMacros("kbd", true).Outcome);
        Assert.Equal(original, kb.Macros);
    }

    [Fact]
    public void UnconfirmedWrongTargetOverflowAndStaleNeverWrite()
    {
        var kb = new SimulatedKeyboard();
        using var driver = kb.Connect();
        driver.Pull(Board);
        driver.PullMacros("kbd");
        var command = Edit(driver);
        Assert.Equal(Outcome.ConfirmationRequired, driver.WriteMacroSlot(command with { Confirmed = false }).Outcome);
        Assert.Equal(Outcome.Locked, driver.WriteMacroSlot(command with { DeviceId = "other" }).Outcome);
        Assert.Equal(Outcome.Invalid, driver.WriteMacroSlot(command with { SlotIndex = 3 }).Outcome);
        Assert.Equal(Outcome.Invalid, driver.WriteMacroSlot(command with { RepeatMode = Mode.Toggle }).Outcome);
        Assert.Equal(Outcome.Invalid, driver.WriteMacroSlot(Edit(driver, new string('x', 56))).Outcome);
        kb.Macros[42] = 4;
        Assert.Equal(Outcome.Locked, driver.WriteMacroSlot(command).Outcome);
        Assert.DoesNotContain((byte)15, kb.Commands);
    }

    [Fact]
    public void ExplicitPermissionRequiredEvenAfterReading()
    {
        var kb = new SimulatedKeyboard();
        using var driver = kb.Connect();
        driver.Pull(Board with { AllowMacros = false });
        Assert.NotNull(driver.PullMacros("kbd").ReadOnlyReason);
        Assert.Equal(Outcome.Locked, driver.WriteMacroSlot(Edit(driver)).Outcome);
        Assert.DoesNotContain((byte)15, kb.Commands);
    }

    [Fact]
    public void InterruptedTransferCanBeRecoveredAfterReopen()
    {
        var kb = new SimulatedKeyboard { DropAfterSet = true };
        using var driver = kb.Connect();
        driver.Pull(Board);
        driver.PullMacros("kbd");
        Assert.Throws<IOException>(() => driver.WriteMacroSlot(Edit(driver)));
        Assert.Null(driver.Current);
        kb.Offline = kb.DropAfterSet = false;
        driver.Pull(Board);
        Assert.True(driver.CanRestoreMacros);
        Assert.Equal(Outcome.Applied, driver.RestoreMacros("kbd", true).Outcome);
        Assert.Equal(new byte[58], kb.Macros);
    }

    [Fact]
    public void ExactFitAndClearOnlyOneSlot()
    {
        var kb = new SimulatedKeyboard();
        using var driver = kb.Connect();
        driver.Pull(Board);
        driver.PullMacros("kbd");
        Assert.Equal(58, driver.WriteMacroSlot(Edit(driver, new string('x', 55))).Bank!.UsedBytes);
        Assert.Equal(3, driver.WriteMacroSlot(Edit(driver) with { Steps = [] }).Bank!.UsedBytes);
        Assert.Equal(new byte[58], kb.Macros);
        Assert.DoesNotContain((byte)16, kb.Commands);
    }
}
