namespace UniHub.Adapter.QmkVia.Tests;

public sealed class DriverTests
{
    private static readonly BoardDefinition Board =
        new(0xCAFE, 1, 12, 5, 16, LightingKind.RgbMatrix, AllowRemap: true, AllowLighting: true, MaxMode: 12);
    private static readonly Position Last = new(1, 4, 15);

    [Fact]
    public void StandardCollectionOnlyAndNoProhibitedDevices()
    {
        Assert.True(Probe.Matches(0xCAFE, 1, 0xFF60, 0x61, 33, 33));
        Assert.False(Probe.Matches(0xCAFE, 1, 0xFF60, 0x62, 33, 33));
        Assert.False(Probe.Matches(0xCAFE, 1, 0xFF61, 0x61, 33, 33));
        Assert.False(Probe.Matches(0xCAFE, 1, 0xFF60, 0x61, 32, 33));
        Assert.False(Probe.Matches(0xCAFE, 1, 0xFF60, 0x61, 33, 32));
        Assert.False(Probe.Matches(0x0451, 0xACE1, 0xFF60, 0x61, 33, 33));
        Assert.False(Probe.Matches(0x3679, 1, 0xFF60, 0x61, 33, 33));
        Assert.False(Probe.Matches(0x18D1, 0xD002, 0xFF60, 0x61, 33, 33));
        Assert.False(Probe.Matches(0x1781, 0x0E3A, 0xFF60, 0x61, 33, 33));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(13)]
    public void UnsupportedProtocolStopsBeforeLayerQuery(byte version)
    {
        var kb = new SimulatedKeyboard { Version = version };
        using var d = kb.Connect();
        Assert.Throws<NotSupportedException>(() => d.Pull(Board));
        Assert.Equal(new byte[] { 1 }, kb.Commands);
        Assert.Equal(1, kb.Closed);
        Assert.Null(d.Current);
    }

    [Fact]
    public void MissingOrWrongDefinitionCannotAuthorizeWrites()
    {
        var kb = new SimulatedKeyboard();
        using var d = kb.Connect();
        Assert.Throws<ArgumentException>(() => d.Pull(Board with { Vid = 2 }));
        Assert.Throws<ArgumentException>(() => d.Pull(Board with { Rows = 0 }));
        Assert.Equal(0, kb.Opens);
        var state = d.Pull();
        Assert.Equal(12, state.Version);
        Assert.Equal(2, state.Layers);
        Assert.Empty(state.Keycodes);
        Assert.Equal(Outcome.Locked, d.SetKey(Last, 4, true).Outcome);
        Assert.Equal(Outcome.Locked, d.SetBrightness(50, true).Outcome);
        Assert.Equal(new byte[] { 1, 0x11 }, kb.Commands);
        Assert.Throws<InvalidDataException>(() => d.Pull(Board with { Version = 10 }));
        Assert.Equal(2, kb.Closed);
        Assert.Null(d.Current);
    }

    [Fact]
    public void PullRejectsZeroLayersOversizedMatrixAndBadBlock()
    {
        var kb = new SimulatedKeyboard { Layers = 0 };
        using var d = kb.Connect();
        Assert.Throws<InvalidDataException>(() => d.Pull(Board));
        kb.Layers = 2;
        Assert.Throws<InvalidDataException>(() => d.Pull(Board with { Rows = 255, Columns = 255 }));
        Assert.DoesNotContain((byte)0x12, kb.Commands);
        kb.BadBlock = true;
        Assert.Throws<InvalidDataException>(() => d.Pull(Board));
        Assert.Equal(3, kb.Closed);
        Assert.Null(d.Current);
        Assert.Equal(Access.Read, d.KeysAccess);
    }

    [Fact]
    public void PullReadsFullMatrixAndShortFinalBlockWithoutSet()
    {
        var kb = new SimulatedKeyboard();
        kb.Map[318] = 0x12;
        kb.Map[319] = 0x34;
        using var d = kb.Connect();
        var state = d.Pull(Board);
        Assert.Equal(160, state.Keycodes.Length);
        Assert.Equal(0x1234, state.KeyAt(Last));
        Assert.Equal(0x1234, d.ReadKey(Last));
        Assert.Equal(12, kb.Sent.Count(p => p[0] == 0x12));
        Assert.Equal(new byte[] { 0x12, 1, 52, 12 }, kb.Sent.Last(p => p[0] == 0x12)[..4]);
        Assert.Equal(new Lighting(1, 100, new(17, 34, 255)), state.Lights);
        Assert.DoesNotContain((byte)5, kb.Commands);
        Assert.DoesNotContain((byte)7, kb.Commands);
    }

    [Fact]
    public void NoUnconfirmedOutOfRangeOrUnapprovedWrites()
    {
        var kb = new SimulatedKeyboard();
        using var d = kb.Connect();
        d.Pull(Board with { AllowRemap = false, AllowLighting = false });
        Assert.Equal(Outcome.Locked, d.SetKey(Last, 4, true).Outcome);
        Assert.Equal(Outcome.Locked, d.SetMode(2, true).Outcome);
        d.Pull(Board);
        kb.Sent.Clear();
        Assert.Equal(Outcome.ConfirmationRequired, d.SetKey(Last, 4).Outcome);
        Assert.Equal(Outcome.ConfirmationRequired, d.SetMode(2).Outcome);
        Assert.Equal(Outcome.Invalid, d.SetKey(Last, 0x7C00, true).Outcome);
        Assert.Equal(Outcome.Invalid, d.SetKey(new(2, 0, 0), 4, true).Outcome);
        Assert.Equal(Outcome.Invalid, d.SetKey(new(0, 5, 0), 4, true).Outcome);
        Assert.Equal(Outcome.Invalid, d.SetKey(new(0, 0, 16), 4, true).Outcome);
        Assert.Equal(Outcome.Invalid, d.SetMode(13, true).Outcome);
        Assert.Equal(Outcome.Invalid, d.SetBrightness(101, true).Outcome);
        Assert.Empty(kb.Sent);
    }

    [Fact]
    public void SetReadsBeforeAfterAndUpdatesImmutableSnapshot()
    {
        var kb = new SimulatedKeyboard();
        using var d = kb.Connect();
        var initial = d.Pull(Board with { Lights = LightingKind.None });
        Assert.Null(initial.Lights);
        Assert.DoesNotContain((byte)8, kb.Commands);
        kb.Sent.Clear();
        Assert.Equal(new KeyResult(Outcome.Applied, 4, 4), d.SetKey(Last, 4, true));
        Assert.Equal(new byte[] { 4, 5, 4 }, kb.Commands);
        Assert.Equal(new byte[] { 5, 1, 4, 15, 0, 4 }, kb.Sent[1][..6]);
        Assert.Equal(0, initial.KeyAt(Last));
        Assert.Equal(4, d.Current!.KeyAt(Last));
        Assert.Equal(Outcome.Applied, d.SetKey(Last, 4, true).Outcome);
        Assert.Equal(new byte[] { 4, 5, 4, 4 }, kb.Commands);
    }

    [Fact]
    public void IgnoredSetDowngradesUntilExplicitRepull()
    {
        var kb = new SimulatedKeyboard { IgnoreWrites = true };
        using var d = kb.Connect();
        d.Pull(Board);
        Assert.Equal(new KeyResult(Outcome.ReadbackMismatch, 4, 0), d.SetKey(Last, 4, true));
        Assert.Equal(Access.Read, d.KeysAccess);
        Assert.Equal(Access.ReadWrite, d.LightsAccess);
        kb.IgnoreWrites = false;
        Assert.Equal(Outcome.Locked, d.SetKey(Last, 4, true).Outcome);
        d.Pull(Board);
        Assert.Equal(1, kb.Closed);
        Assert.Equal(Outcome.Applied, d.SetKey(Last, 4, true).Outcome);
    }

    [Fact]
    public void ExternalChangesStopBeforeFirstWrite()
    {
        var kb = new SimulatedKeyboard();
        using var d = kb.Connect();
        d.Pull(Board);
        kb.Map[319] = 9;
        kb.Light[3] = 42;
        Assert.Equal(new KeyResult(Outcome.Locked, 4, 9), d.SetKey(Last, 4, true));
        var result = d.SetMode(2, true);
        Assert.Equal(Outcome.Locked, result.Outcome);
        Assert.Equal(42, result.Actual!.Speed);
        Assert.DoesNotContain((byte)5, kb.Commands);
        Assert.DoesNotContain((byte)7, kb.Commands);
    }

    [Theory]
    [InlineData(9, LightingKind.RgbLight)]
    [InlineData(10, LightingKind.RgbMatrix)]
    [InlineData(11, LightingKind.RgbLight)]
    [InlineData(12, LightingKind.RgbMatrix)]
    public void LightingRoundTripsAndChecksEntireGroup(byte version, LightingKind kind)
    {
        var kb = new SimulatedKeyboard { Version = version };
        using var d = kb.Connect();
        d.Pull(Board with { Version = version, Lights = kind });
        Assert.Equal(Outcome.Applied, d.SetBrightness(50, true).Outcome);
        Assert.Equal(128, d.Current!.Lights!.Color.Value);
        Assert.Equal(Outcome.Applied, d.SetMode(3, true).Outcome);
        Assert.Equal(Outcome.Applied, d.SetSpeed(75, true).Outcome);
        Assert.Equal(Outcome.Applied, d.SetMode(1, true).Outcome);
        var result = d.SetHsv(new(90, 200, 230), true);
        Assert.Equal(Outcome.Applied, result.Outcome);
        Assert.Equal(new Lighting(1, 75, new(90, 200, 230)), result.Actual);
        Assert.Equal(result.Target, result.Actual);
        Assert.Equal(6, kb.Commands.Count(c => c == 7));
        Assert.Equal(new byte[] { 7, 8, 8, 8, 8, 7, 8, 8, 8, 8 }, kb.Commands[^10..]);
        if (version >= 11)
            Assert.All(kb.Sent.Where(p => p[0] is 7 or 8),
                p => Assert.Equal(kind == LightingKind.RgbMatrix ? 3 : 2, p[1]));
    }

    [Fact]
    public void HsvStopsBeforeBrightnessOnFirstMismatch()
    {
        var kb = new SimulatedKeyboard { IgnoreWrites = true };
        using var d = kb.Connect();
        d.Pull(Board);
        var result = d.SetHsv(new(99, 200, 100), true);
        Assert.Equal(Outcome.ReadbackMismatch, result.Outcome);
        Assert.Equal(new Hsv(99, 200, 100), result.Target!.Color);
        Assert.Equal(new Hsv(17, 34, 255), result.Actual!.Color);
        Assert.Equal(Outcome.Locked, d.SetSpeed(25, true).Outcome);
        Assert.Single(kb.Sent, p => p[0] == 7);
        Assert.Equal(Access.ReadWrite, d.KeysAccess);
        kb.IgnoreWrites = false;
        d.Pull(Board);
        Assert.Equal(Outcome.Applied, d.SetHsv(new(99, 200, 100), true).Outcome);
    }

    [Fact]
    public void DisconnectReleaseAndDisposeInvalidateState()
    {
        var kb = new SimulatedKeyboard();
        var d = kb.Connect();
        d.Pull(Board);
        kb.Offline = true;
        Assert.Throws<IOException>(() => d.SetKey(Last, 4, true));
        Assert.Equal(1, kb.Closed);
        Assert.Null(d.Current);
        kb.Offline = false;
        d.Pull(Board);
        d.Release();
        d.Release();
        Assert.Equal(2, kb.Closed);
        Assert.Null(d.Current);
        Assert.Equal(Outcome.Locked, d.SetKey(Last, 4, true).Outcome);
        d.Pull(Board);
        d.Dispose();
        Assert.Equal(3, kb.Closed);
        Assert.Throws<ObjectDisposedException>(() => d.Pull(Board));
    }

    [Fact]
    public void SendBoundaryRejectsEveryNonWhitelistedOpcodeBeforeTransfer()
    {
        using var kb = new SimulatedKeyboard();
        for (int opcode = 0; opcode <= 255; opcode++)
        {
            if (opcode is 1 or 4 or 5 or 0x11 or 0x12 or 7 or 8 or 0x0C or 0x0D) continue;
            var report = new byte[32];
            report[0] = (byte)opcode;
            Assert.Throws<InvalidDataException>(() => kb.Exchange(report, 12, LightingKind.RgbMatrix));
        }
        var bare = new byte[32];
        bare[0] = 8;
        Assert.Throws<InvalidDataException>(() => kb.Exchange(bare, 12, LightingKind.RgbMatrix));
        Assert.Empty(kb.Sent);
    }

    [Fact]
    public void LostReadbackDoesNotRetryOrClaimSuccess()
    {
        var kb = new SimulatedKeyboard { DropAfterSet = true };
        using var d = kb.Connect();
        d.Pull(Board);
        Assert.Throws<IOException>(() => d.SetKey(Last, 4, true));
        Assert.Null(d.Current);
        Assert.Equal(1, kb.Closed);
        Assert.Equal(Outcome.Locked, d.SetKey(Last, 4, true).Outcome);
        kb.Offline = false;
        Assert.Equal(4, d.Pull(Board).KeyAt(Last));
        Assert.Single(kb.Sent, p => p[0] == 5);
    }

    [Fact]
    public void ModifiedKeyUsesBothBytesForWriteAndReadback()
    {
        var kb = new SimulatedKeyboard();
        using var d = kb.Connect();
        d.Pull(Board);
        Assert.Equal(Outcome.Applied, d.SetKey(Last, 0x0106, true).Outcome);
        Assert.Equal("LCTL(KC_C)", Codec.KeyName(d.ReadKey(Last)));
        Assert.Equal(new byte[] { 1, 6 }, kb.Map[^2..]);
        Assert.Equal(0x0106, d.Pull(Board).KeyAt(Last));
    }
}
