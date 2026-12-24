using System.Text.Json;
using UniHub.Adapter.OpenRgbBridge;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class MsiMysticLight761Tests
{
    private static byte[] Capture()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "UniHub.Adapter.OpenRgbBridge", "fixtures", "msi-0db0-0076-761.json")));
        return Convert.FromHexString(doc.RootElement.GetProperty("reportHex").GetString()!);
    }

    private sealed class Feature : IMsiFeature
    {
        internal byte[] Data = Capture();
        internal int Reads, Writes;
        internal bool Busy, Ignore, Closed, DisconnectAfterWrite;

        public bool SharingViolation => Busy;
        public bool AcquireWriter() => !Busy;
        public byte[] Read()
        {
            Reads++;
            if (DisconnectAfterWrite && Writes > 0) throw new IOException();
            return [.. Data];
        }
        public void Send(byte[] snapshot)
        {
            Assert.False(Closed || Busy);
            Assert.Equal(761, snapshot.Length);
            Assert.Equal(0x50, snapshot[0]);
            Assert.Equal(0, snapshot[289]);
            Writes++;
            if (!Ignore) Data = [.. snapshot];
        }
        public void Dispose() => Closed = true;
    }

    [Fact]
    public void SharingViolationPreservesReportAndRetryDoesNotWrite()
    {
        var feature = new Feature { Busy = true };
        using var driver = new MsiMysticLight761Driver(() => feature);
        Assert.True(driver.Pull());
        Assert.Equal(761, feature.Data.Length);
        Assert.Equal(0x50, feature.Data[0]);
        Assert.Equal("检测到 LEDKeeper2.exe 占用主板灯控句柄，退出 MSI Center 灯光进程后点「重试」即可接管", driver.Notice);
        Assert.Equal(Access.Read, driver.Access);
        feature.Busy = false;
        Assert.True(driver.Pull());
        Assert.Null(driver.Notice);
        Assert.Equal(Access.ReadWrite, driver.Access);
        Assert.Equal(0, feature.Writes);
    }

    [Fact]
    public void ReferenceMapsPopulatedRowsOnly()
    {
        var data = Capture();
        var lights = MsiConfig.Decode(data);
        Assert.Equal(9, lights.Length);
        Assert.All(lights, z =>
        {
            Assert.Equal(MsiMode.Static, z.Mode);
            Assert.Equal(0u, z.Rgb);
        });
        Assert.Equal(MsiZone.Jrgb1, lights[7].Zone);
        Assert.Equal(MsiZone.SelectAll, lights[8].Zone);
        Assert.Throws<InvalidDataException>(() => MsiConfig.Decode(data[..290]));
        Assert.Throws<InvalidDataException>(() => MsiConfig.Decode(new byte[761]));
    }

    [Theory]
    [InlineData(0, 0x52)]
    [InlineData(1, 11)]
    [InlineData(289, 1)]
    [InlineData(290, 1)]
    [InlineData(1, 255)]
    [InlineData(177, 2)]
    public void InvalidSnapshotNeverArms(int offset, byte value)
    {
        var feature = new Feature();
        feature.Data[offset] = value;
        using var driver = new MsiMysticLight761Driver(() => feature);
        Assert.False(driver.Pull());
        Assert.Equal(Outcome.Locked, driver.Blackout());
        Assert.True(feature.Closed);
        Assert.Equal(0, feature.Writes);
    }

    [Fact]
    public void FactoryModeRestoresTheEntireReferenceReportWithoutEnablingANewEffect()
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "UniHub.Adapter.OpenRgbBridge", "fixtures", "msi-0db0-0076-mode10.json")));
        var original = Convert.FromHexString(doc.RootElement.GetProperty("reportHex").GetString()!);
        var hashes = doc.RootElement.GetProperty("sha256");
        var feature = new Feature { Data = [.. original] };
        void Verify(string key) => Assert.Equal(hashes.GetProperty(key).GetString(),
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(feature.Data)));
        using var driver = new MsiMysticLight761Driver(() => feature);
        Assert.True(driver.Pull());
        Assert.Equal(8, driver.Current.Count(z => z.ModeName == "出厂模式 10"));
        Assert.Equal(MsiMode.Disabled, driver.Current.Single(z => z.Zone == MsiZone.SelectAll).Mode);
        Assert.Equal(Outcome.Invalid, driver.SetMode(MsiMode.Factory10));
        Assert.Equal(0, feature.Writes);
        Verify("before");
        Assert.Equal(Outcome.Applied, driver.SetColor(0x10B981));
        Verify("green");
        Assert.Equal(Outcome.Applied, driver.Blackout());
        Verify("black");
        Assert.Equal(Outcome.Applied, driver.Restore());
        Verify("restore");
        Assert.Equal(original, feature.Data);
        Assert.Equal(3, feature.Writes);
    }

    [Fact]
    public void NativeTransactionPreservesOtherZonesAndRestoresExactBaseline()
    {
        var feature = new Feature();
        feature.Data[2] = 123;
        feature.Data[12] = 7;
        byte[] baseline = [.. feature.Data];
        using var driver = new MsiMysticLight761Driver(() => feature);
        Assert.Equal(Outcome.Locked, driver.SetColor(0));
        Assert.True(driver.Pull());
        Assert.Equal(0, feature.Writes);
        Assert.Equal(Outcome.Invalid, driver.SetColor(0x1000000));
        Assert.Equal(Outcome.Invalid, driver.SetColor(0, (MsiZone)99));
        Assert.Equal(Outcome.Invalid, driver.SetMode(MsiMode.Direct));
        Assert.Equal(Outcome.Applied, driver.SetMode(MsiMode.Breathing, 0x123456, MsiZone.Jargb2));
        Assert.Equal(1, feature.Writes);
        Assert.Equal(6, feature.Reads);
        Assert.Equal(baseline[..17], feature.Data[..17]);
        Assert.Equal(baseline[33..], feature.Data[33..]);
        Assert.Equal("04123456", Convert.ToHexString(feature.Data[17..21]));
        Assert.Equal(0x35, feature.Data[31]);
        Assert.Equal(Outcome.Applied, driver.SetMode(MsiMode.Rainbow));
        Assert.All(driver.Current, light => Assert.Equal(MsiMode.Rainbow, light.Mode));
        Assert.Equal(Outcome.Applied, driver.Blackout());
        Assert.All(driver.Current, light => Assert.Equal(0u, light.Rgb));
        Assert.True(driver.Pull());
        Assert.True(driver.CanRestore);
        Assert.Equal(Outcome.Applied, driver.Restore());
        Assert.Equal(baseline, feature.Data);
        Assert.False(driver.CanRestore);
        driver.Pause();
        Assert.True(feature.Closed);
        Assert.False(driver.Pull());
        Assert.Equal(Outcome.Locked, driver.SetColor(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedReadbackLatchesThroughPullAndBlocksRestore(bool disconnect)
    {
        var first = new Feature { Ignore = true, DisconnectAfterWrite = disconnect };
        var second = new Feature();
        var devices = new Queue<IMsiFeature>([first, second]);
        using var driver = new MsiMysticLight761Driver(devices.Dequeue);
        Assert.True(driver.Pull());
        Assert.Equal(Outcome.ReadbackMismatch, driver.SetColor(0x123456));
        Assert.True(first.Closed);
        Assert.Equal(1, first.Writes);
        Assert.True(driver.Pull());
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(Outcome.Locked, driver.Restore());
        Assert.Equal(Outcome.Locked, driver.Blackout());
        Assert.Equal(0, second.Writes);
    }

    [Fact]
    public void ChangesBetweenPullAndWriteAreNeverOverwritten()
    {
        var feature = new Feature();
        using var driver = new MsiMysticLight761Driver(() => feature);
        Assert.True(driver.Pull());
        feature.Data[2]++;
        Assert.Equal(Outcome.Locked, driver.SetColor(4));
        Assert.Equal(0, feature.Writes);
        Assert.Equal(Access.Read, driver.Access);
        Assert.True(feature.Closed);
    }

    [Fact]
    public void SharingConflictAndMaintenanceAreReadOnly()
    {
        var feature = new Feature { Busy = true };
        using var driver = new MsiMysticLight761Driver(() => feature);
        Assert.True(driver.Pull());
        Assert.Equal(Access.Read, driver.Access);
        Assert.NotEmpty(driver.Current);
        Assert.Equal(Outcome.Locked, driver.Blackout());
        driver.SetMaintenance(true);
        driver.Resume();
        Assert.False(driver.Pull());
        Assert.True(feature.Closed);
        Assert.Equal(0, feature.Writes);
    }

    [Fact]
    public async Task NoSdkNeededForNativeLighting()
    {
        var feature = new Feature();
        using var lighting = new MsiLighting(new(() => feature), _ => throw new IOException());
        Assert.True(await lighting.PullAsync());
        Assert.Empty(lighting.Dimms);
        Assert.Equal(Outcome.Applied, await lighting.SetColorAsync(0x123456));
        Assert.Equal(Outcome.Applied, await lighting.BlackoutAsync());
        Assert.Equal(2, feature.Writes);
        lighting.Pause();
        Assert.True(feature.Closed);
        Assert.Equal(Outcome.Locked, await lighting.BlackoutAsync());
    }

    [Fact]
    public async Task ZoneOffLeavesOtherZonesAndFourDimmsUntouched()
    {
        var feature = new Feature();
        feature.Data[18] = 111;
        byte[] before = [.. feature.Data];
        using var lights = new MsiLighting(new(() => feature), _ => new(new Discovery(4)));
        Assert.True(await lights.PullAsync());
        Assert.Equal(4, lights.Dimms.Count);
        Assert.Equal(Outcome.Invalid, lights.BlackoutZone(null!));
        Assert.Equal(Outcome.Invalid, lights.BlackoutZone("SelectAll"));
        Assert.Equal(Outcome.Applied, lights.BlackoutZone("Jargb2"));
        Assert.Equal(before[..17], feature.Data[..17]);
        Assert.Equal(before[33..], feature.Data[33..]);
        Assert.Equal(0u, lights.Zones.Single(z => z.Zone == MsiZone.Jargb2).Rgb);
        Assert.Equal(1, feature.Writes);
        Assert.Contains(LightEffect.Rainbow, lights.SupportedEffects());
        using var sdk = new MsiLighting { UseSdkBoard = true };
        Assert.Equal(LightEffect.Static, Assert.Single(sdk.SupportedEffects()));
        Assert.Equal(Outcome.Invalid, sdk.BlackoutZone("Jargb2"));
    }

    [Fact]
    public async Task NativeMemoryPrecedesSdkAndMissingNativeFallsBack()
    {
        var feature = new Feature();
        int connections = 0;
        MemoryLights? native = new(4, true, false, "静态", 0);
        var requests = new List<MemoryAction>();
        using var lights = new MsiLighting(new(() => feature), _ => { connections++; return new(new Discovery(4)); })
        {
            NativeMemory = (request, _) =>
            {
                requests.Add(request.Action);
                return new(new Reply(native == null ? Outcome.NotFound : Outcome.Applied, null!, []) { Memory = native });
            }
        };
        Assert.True(await lights.PullAsync());
        Assert.Equal(Outcome.Applied, await lights.SetColorAsync(0x10B981));
        Assert.Equal(Outcome.Applied, await lights.BlackoutAsync());
        Assert.Equal(new[] { MemoryAction.Read, MemoryAction.Static, MemoryAction.Off }, requests);
        Assert.Equal(0, connections);
        native = null;
        Assert.True(await lights.PullAsync());
        Assert.Equal(1, connections);
        Assert.Equal(4, lights.Dimms.Count);
    }

    // Discovery-only SDK v3 replay. The board is deliberately interleaved with RAM.
    private sealed class Discovery(int dimms) : MemoryStream
    {
        private static byte[] Controller(uint index)
        {
            using var payload = new MemoryStream();
            using var writer = new BinaryWriter(payload);
            void Text(string text)
            {
                writer.Write((ushort)(text.Length + 1));
                writer.Write(System.Text.Encoding.ASCII.GetBytes(text + "\0"));
            }
            writer.Write(0);
            writer.Write(index == 2 ? 0 : 1);
            Text(index == 2 ? "OtherBoard" : $"DDR5 {index}");
            for (int i = 0; i < 5; i++) Text("");
            writer.Write((ushort)1);
            writer.Write(0);
            Text("Direct");
            writer.Write(new byte[44]);
            writer.Write(1);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            Text("LED");
            writer.Write(0);
            writer.Write((ushort)1);
            writer.Write(0);
            payload.Position = 0;
            writer.Write((int)payload.Length);
            return payload.ToArray();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var packet = Codec.Decode(buffer.Span[..16]);
            byte[] reply = packet.PacketId switch
            {
                40 => BitConverter.GetBytes(3),
                0 => BitConverter.GetBytes(dimms + 1),
                1 => Controller(packet.DeviceId),
                _ => throw new InvalidOperationException("Unexpected SDK write.")
            };
            SetLength(0);
            Write(Codec.Encode(packet with { PayloadSize = (uint)reply.Length }));
            Write(reply);
            Position = 0;
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(8)]
    [InlineData(9)]
    public async Task SdkSelectsUpToEightDimmsAndNeverTheBoard(int count)
    {
        var feature = new Feature();
        using var lighting = new MsiLighting(new(() => feature), _ => new(new Discovery(count)));
        Assert.True(await lighting.PullAsync());
        Assert.Equal(Access.ReadWrite, lighting.BoardAccess);
        Assert.Equal(count <= 8 ? count : 0, lighting.Dimms.Count);
        Assert.All(lighting.Dimms, target => Assert.True(target.IsMemory && target.Index != 2));
        Assert.Equal(0, feature.Writes);
        lighting.SetMaintenance(true);
        Assert.Equal(Outcome.Locked, await lighting.BlackoutAsync());
        Assert.Empty(lighting.Dimms);
    }

    [Fact]
    public async Task SdkCanSelectOtherBoardAndTwoDimms()
    {
        using var bridge = new MsiLighting(new(() => throw new InvalidOperationException()), _ => new(new Discovery(2)))
            { UseSdkBoard = true };
        Assert.True(await bridge.PullAsync());
        Assert.Equal(Access.ReadWrite, bridge.BoardAccess);
        Assert.Equal("OtherBoard", bridge.BoardNotice);
        Assert.Equal(2, bridge.Dimms.Count);
    }

    [Fact]
    public async Task BoardEffectsUseNativeReportAndRestoreEveryByte()
    {
        var feature = new Feature();
        feature.Data[2] = 0xAA;
        byte[] baseline = [.. feature.Data];
        using var bridge = new MsiLighting(new(() => feature), _ => throw new IOException());
        Assert.True(await bridge.PullAsync(discoverMemory: false));
        foreach (var (effect, expected) in new[] { (LightEffect.Static, MsiMode.Static),
            (LightEffect.Breathing, MsiMode.Breathing), (LightEffect.Rainbow, MsiMode.Rainbow) })
        {
            Assert.Equal(Outcome.Applied, bridge.SetEffect(effect, 0x123456));
            Assert.All(bridge.Zones, z => Assert.Equal(expected, z.Mode));
        }
        Assert.Equal(Outcome.Applied, bridge.SetEffect(LightEffect.Static, 0));
        Assert.All(bridge.Zones, z => Assert.Equal(0u, z.Rgb));
        Assert.Equal(Outcome.Applied, await bridge.RestoreAsync());
        Assert.Equal(baseline, feature.Data);
    }
}
