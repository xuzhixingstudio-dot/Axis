using UniHub.Shared;
using Lights = System.Collections.Immutable.ImmutableSortedDictionary<byte, UniHub.Adapter.BoardRgbVendors.Light>;

namespace UniHub.Adapter.BoardRgbVendors.Tests;

public sealed class DriverTests
{
    private static readonly Light Red = new(LightingMode.Static, 255);
    private static readonly Light Blue = new(LightingMode.Static, Blue: 255);
    private static readonly Lights Initial = Lights.Empty.Add(0, Red).Add(5, Blue);

    private sealed class Replay : Reports
    {
        internal readonly List<byte[]> Queries = [];
        internal readonly List<byte[]> Sent = [];
        internal int Closes;
        internal int FailAt = -1;
        internal byte[] Fusion = Fixture.Get("fusionInfo");

        internal override byte[] Query(byte[] request)
        {
            Queries.Add(request);
            Assert.All(request[2..], x => Assert.Equal(0, x));
            return (request.Length, request[0], request[1]) switch
            {
                (64, 0xCC, 0x60) => Fusion,
                (65, 0xEC, 0x82) => Fixture.Get("auraFirmware"),
                (65, 0xEC, 0xB0) => Fixture.Get("auraConfig"),
                _ => throw new InvalidDataException()
            };
        }

        internal override void Send(byte[] report)
        {
            if (Sent.Count == FailAt) throw new IOException("Simulated disconnect");
            Assert.True(WindowsReports.Allowed(report[0] == 0xCC ? BoardFamily.Gigabyte : BoardFamily.Asus, report));
            Sent.Add(report);
        }

        public override void Dispose() => Closes++;
    }

    [Fact]
    public void DefaultFusionDoesNotWriteOrClaimColors()
    {
        var replay = new Replay();
        using var driver = new GigabyteRgbFusion2Driver(replay);
        Assert.Empty(replay.Queries);
        Assert.Null(driver.Pull().Zones);
        Assert.Single(replay.Queries);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Throws<InvalidOperationException>(() => driver.Off());
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void DefaultAuraUsesOnlyFirmwareAndConfigQueries()
    {
        var replay = new Replay();
        using var driver = new AsusAuraUsbDriver(replay);
        Assert.Empty(replay.Queries);
        Assert.Null(driver.Pull().Zones);
        Assert.Equal(new byte[] { 0x82, 0xB0 }, replay.Queries.Select(q => q[1]));
        Assert.Throws<InvalidOperationException>(() => driver.Restore());
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void AuthorizationWithoutIndependentReaderCannotWrite()
    {
        var replay = new Replay();
        using var driver = new AsusAuraUsbDriver(replay, new(_ => null, (_, _) => true));
        driver.Pull();
        Assert.Equal(Access.Read, driver.Access);
        Assert.Throws<InvalidOperationException>(() => driver.Off());
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void WritesRequirePullPermissionAndKnownZone()
    {
        var replay = new Replay();
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => Initial, (_, _) => false));
        Assert.Throws<InvalidOperationException>(() => driver.Off());
        driver.Pull();
        Assert.Throws<ArgumentOutOfRangeException>(() => driver.SetZone(2, Blue));
        Assert.Throws<UnauthorizedAccessException>(() => driver.Off());
        Assert.Throws<UnauthorizedAccessException>(() => driver.Restore());
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void FusionWritesOnlyRequestedHeaderAndIndependentlyChecksWholeSnapshot()
    {
        var replay = new Replay();
        var pulse = new Light(LightingMode.Pulse, 0x12, 0x34, 0x56, 100, 7);
        int samples = 0;
        using var driver = new GigabyteRgbFusion2Driver(replay,
            new(_ => ++samples == 3 ? Initial.SetItem(5, pulse) : Initial,
                (_, changes) => changes.Count == 1 && changes[5] == pulse));
        driver.Pull();
        var result = driver.SetZone(5, pulse with { Brightness = 500 });
        Assert.True(result.Verified);
        Assert.Equal(Red, result.Actual.Zones![0]);
        Assert.Equal(3, replay.Queries.Count);
        Assert.Equal(3, samples);
        Assert.Equal(Fixture.Get("fusionPulse"), replay.Sent[0]);
        Assert.Equal(Fixture.Get("fusionApply"), replay.Sent[1]);
    }

    [Fact]
    public void OffThenRestoreUsesOriginalPerZoneBaselineAndOneCommitPerBatch()
    {
        var replay = new Replay();
        var dark = Lights.Empty.Add(0, new(LightingMode.Off, Brightness: 0)).Add(5, new(LightingMode.Off, Brightness: 0));
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => replay.Sent.Count == 3 ? dark : Initial,
            (_, _) => true));
        driver.Pull();
        Assert.True(driver.Off().Verified);
        Assert.Equal(new byte[] { 0x20, 0x25, 0x28 }, replay.Sent.Select(x => x[1]));
        Assert.Equal(0x21, replay.Sent[2][2]);
        Assert.All(replay.Sent.Take(2), packet => Assert.All(packet[12..], b => Assert.Equal(0, b)));
        driver.Pull();
        Assert.Equal(Initial, driver.Baseline);
        Assert.True(driver.Restore().Verified);
        Assert.Equal(6, replay.Sent.Count);
        Assert.Equal(255, replay.Sent[3][16]);
        Assert.Equal(255, replay.Sent[4][14]);
    }

    [Fact]
    public void AuraFixedChannelWritesModeAndMaskWithoutSaving()
    {
        var replay = new Replay();
        var initial = Lights.Empty.Add(0, Red);
        var expected = initial.SetItem(0, new(LightingMode.Pulse, 0x12, 0x34, 0x56));
        using var driver = new AsusAuraUsbDriver(replay, new(_ => replay.Sent.Count == 2 ? expected : initial,
            (_, _) => true));
        driver.Pull();
        Assert.True(driver.SetAll(expected[0]).Verified);
        Assert.Equal(6, replay.Queries.Count);
        Assert.Equal(2, replay.Sent.Count);
        Assert.Equal(Fixture.Get("auraMode"), replay.Sent[0]);
        Assert.Equal(Fixture.Get("auraColor"), replay.Sent[1]);
    }

    [Fact]
    public void AuraDirectIsExplicitAndNoSaveIsSent()
    {
        var replay = new Replay();
        var initial = Lights.Empty.Add(1, Blue);
        var led = new Light(LightingMode.DirectStatic, 60, 90, 120, LedCount: 21);
        using var driver = new AsusAuraUsbDriver(replay, new(_ => replay.Sent.Count == 3 ? initial.SetItem(1, led) : initial,
            (_, _) => true));
        driver.Pull();
        Assert.True(driver.SetZone(1, led).Verified);
        Assert.Equal(new byte[] { 0x35, 0x40, 0x40 }, replay.Sent.Select(x => x[1]));
        Assert.Equal(0x80, replay.Sent[^1][2]);
    }

    [Fact]
    public void OrdinaryPollCannotSilentlyAdoptAnExternalWrite()
    {
        var replay = new Replay();
        var actual = Initial;
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => actual, (_, _) => true));
        driver.Pull();
        actual = Initial.SetItem(0, Blue);
        Assert.Equal(Blue, driver.Pull().Zones![0]);
        driver.Pull();
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.Throws<InvalidOperationException>(() => driver.Off());
        driver.Retry();
        Assert.Equal(Access.ReadWrite, driver.Access);
        Assert.Equal(Initial, driver.Baseline);
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void UnsupportedReadbackIsReportedWithoutReencodingIt()
    {
        var replay = new Replay();
        var malformed = Initial.SetItem(0, new Light((LightingMode)250));
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => replay.Sent.Count > 0 ? malformed : Initial,
            (_, _) => true));
        driver.Pull();
        var result = driver.Off();
        Assert.False(result.Verified);
        Assert.Equal(malformed, result.Actual.Zones);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Throws<ArgumentOutOfRangeException>(() => driver.Retry());
        Assert.Equal(Health.Degraded, driver.Health);
    }

    [Fact]
    public void FailedPollRevokesAccessUntilSuccessfulManualRetry()
    {
        var replay = new Replay();
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => Initial, (_, _) => true));
        driver.Pull();
        replay.Fusion[0] = 0;
        Assert.Throws<InvalidDataException>(() => driver.Pull());
        Assert.Null(driver.Current);
        replay.Fusion[0] = 0xCC;
        driver.Pull();
        Assert.Equal(Access.Read, driver.Access);
        driver.Retry();
        Assert.Equal(Access.ReadWrite, driver.Access);
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void ExternalChangeBeforeWriteStopsWithoutSending()
    {
        var replay = new Replay();
        var actual = Initial;
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => actual, (_, _) => true));
        driver.Pull();
        actual = Initial.SetItem(0, Blue);
        var result = driver.Off();
        Assert.False(result.Verified);
        Assert.NotNull(result.Warning);
        Assert.Equal(Blue, result.Actual.Zones![0]);
        Assert.Empty(replay.Sent);
        Assert.Equal(Health.Degraded, driver.Health);
    }

    [Fact]
    public void MismatchInUntouchedZoneStopsWritesUntilExplicitRetry()
    {
        var replay = new Replay();
        var other = Initial.SetItem(0, Blue).SetItem(5, Red);
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => replay.Sent.Count > 0 ? other : Initial,
            (_, _) => true));
        driver.Pull();
        var result = driver.SetZone(0, Blue);
        Assert.False(result.Verified);
        Assert.Equal(Blue, result.Target[5]);
        Assert.Equal(Red, result.Actual.Zones![5]);
        Assert.Equal(Health.Degraded, driver.Health);
        driver.Pull();
        Assert.Equal(Access.Read, driver.Access);
        Assert.Throws<InvalidOperationException>(() => driver.Restore());
        driver.Retry();
        Assert.Equal(Access.ReadWrite, driver.Access);
        Assert.Equal(Health.Healthy, driver.Health);
        Assert.Equal(2, replay.Sent.Count);
    }

    [Fact]
    public void AuraLostReadbackCannotBeInferredFromConfig()
    {
        var replay = new Replay();
        using var driver = new AsusAuraUsbDriver(replay, new(_ => replay.Sent.Count == 0 ? Lights.Empty.Add(0, Red) : null,
            (_, _) => true));
        driver.Pull();
        var result = driver.Off();
        Assert.False(result.Verified);
        Assert.Null(result.Actual.Zones);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Throws<InvalidDataException>(() => driver.Retry());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void DisconnectDuringBatchDoesNotRetryOrContinue(int failAt)
    {
        var replay = new Replay { FailAt = failAt };
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => Initial, (_, _) => true));
        driver.Pull();
        Assert.Throws<IOException>(() => driver.Off());
        Assert.Equal(failAt, replay.Sent.Count);
        Assert.DoesNotContain(replay.Sent, x => x[1] == 0x28);
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.Null(driver.Current);
        Assert.Equal(Access.Read, driver.Access);
    }

    [Theory]
    [InlineData(44, 1)]
    [InlineData(47, 1)]
    [InlineData(52, 5)]
    public void InvalidCalibrationPreventsBaselineAndWrites(int offset, byte value)
    {
        var replay = new Replay();
        replay.Fusion[offset] = value;
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => Initial, (_, _) => true));
        Assert.Throws<InvalidDataException>(() => driver.Pull());
        Assert.Null(driver.Baseline);
        Assert.Throws<InvalidOperationException>(() => driver.Off());
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void DifferentIdentityInvalidatesBaseline()
    {
        var replay = new Replay();
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => Initial, (_, _) => true));
        driver.Pull();
        replay.Fusion[56]++;
        Assert.False(driver.Off().Verified);
        Assert.Throws<InvalidDataException>(() => driver.Retry());
        Assert.Empty(replay.Sent);
    }

    [Fact]
    public void ReleaseIsIdempotentAndRevokesBaseline()
    {
        var replay = new Replay();
        using var driver = new GigabyteRgbFusion2Driver(replay, new(_ => Initial, (_, _) => true));
        driver.Pull();
        driver.Release();
        driver.Release();
        Assert.Equal(1, replay.Closes);
        Assert.Null(driver.Current);
        Assert.Null(driver.Baseline);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Throws<ObjectDisposedException>(() => driver.Pull());
        Assert.Throws<ObjectDisposedException>(() => driver.Restore());
    }

    [Fact]
    public void ReleaseFromAuthorizationCancelsWrite()
    {
        var replay = new Replay();
        AsusAuraUsbDriver? driver = null;
        driver = new(replay, new(_ => Lights.Empty.Add(0, Red), (_, _) => { driver!.Release(); return true; }));
        driver.Pull();
        Assert.Throws<ObjectDisposedException>(() => driver.Off());
        Assert.Empty(replay.Sent);
        Assert.Equal(1, replay.Closes);
    }
}
