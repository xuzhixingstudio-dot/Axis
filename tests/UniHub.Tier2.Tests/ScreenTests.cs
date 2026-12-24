using System.Text.Json;
using UniHub.Adapter.LiveScreenGuard;
using UniHub.Shared;

namespace UniHub.Tier2.Tests;

public sealed class ScreenTests
{
    private readonly FakeTimeProvider clock = new();

    private static bool Enqueue(Driver driver, byte red = 255) =>
        driver.TryEnqueue(Command.LiveFrame, 1, 1, [red, 0, 0]);

    [Fact]
    public void FixtureMatchesLiveEnvelopeAndRejectsTruncationAndWrongMagic()
    {
        using var sample = JsonDocument.Parse(Samples.Load("LiveScreenGuard", "live-screen-sample.json"));
        var root = sample.RootElement;
        var pixels = Convert.FromHexString(root.GetProperty("rgb24Hex").GetString()!);
        var frame = Codec.Encode(Command.LiveFrame, root.GetProperty("width").GetUInt16(),
            root.GetProperty("height").GetUInt16(), pixels);
        Assert.Equal(root.GetProperty("frameHex").GetString(), Convert.ToHexString(frame));
        Assert.Equal(pixels, Codec.Decode(frame, out var width, out var height).ToArray());
        Assert.Equal(2, width);
        Assert.Equal(1, height);
        Assert.Throws<InvalidDataException>(() => Codec.Decode(frame[..^1], out _, out _));
        frame[0] = 0;
        Assert.Throws<InvalidDataException>(() => Codec.Decode(frame, out _, out _));
    }

    [Theory]
    [InlineData(Command.Flash)]
    [InlineData(Command.Bootloader)]
    [InlineData(Command.BootAnimation)]
    [InlineData((Command)0)]
    [InlineData((Command)255)]
    public void RejectsNonLiveCommandsAtBothBoundaries(Command command)
    {
        var driver = new Driver(0x1A2C, 0x151D, clock);
        Assert.Throws<NotSupportedException>(() => Codec.Encode(command, 1, 1, [0, 0, 0]));
        Assert.Throws<NotSupportedException>(() => driver.TryEnqueue(command, 1, 1, [0, 0, 0]));
        Assert.Equal(0, driver.BufferedBytes);
    }

    [Fact]
    public void UlanziAndUnknownDevicesCannotConstructDriver()
    {
        var error = Assert.Throws<NotSupportedException>(() => new Driver(0x18D1, 0xD002, clock));
        Assert.Contains("Ulanzi Bootloader", error.Message);
        Assert.Throws<NotSupportedException>(() => new Driver(0x0DB0, 0x151D, clock));
    }

    [Theory]
    [InlineData(0x1A2C, 0x151D, 15, 666667)]
    [InlineData(0x0DB0, 0x84DF, 2, 5000000)]
    public void TwoSlotsDropIncomingAndThrottleRenderAcrossWrap(ushort vendor, ushort product, int fps, long ticks)
    {
        var driver = new Driver(vendor, product, clock);
        Assert.Equal(fps, driver.MaxFps);
        Assert.Equal(Access.Read, driver.Access);
        Assert.True(Enqueue(driver, 1));
        Assert.True(Enqueue(driver, 2));
        Assert.False(Enqueue(driver, 3));
        Assert.True(driver.TryRender(out var width, out var height));
        Assert.Equal(1, width);
        Assert.Equal(1, height);
        Assert.Equal(1, driver.PreviewRgb24[0]);
        Assert.True(Enqueue(driver, 4));
        clock.Advance(TimeSpan.FromTicks(ticks - 1));
        Assert.False(driver.TryRender(out _, out _));
        clock.Advance(TimeSpan.FromTicks(1));
        Assert.True(driver.TryRender(out _, out _));
        Assert.Equal(2, driver.PreviewRgb24[0]);
        clock.Advance(TimeSpan.FromTicks(ticks));
        Assert.True(driver.TryRender(out _, out _));
        Assert.Equal(4, driver.PreviewRgb24[0]);
        Assert.Equal(Codec.HeaderSize + 3, driver.BufferedBytes);
    }

    [Fact]
    public void BufferLimitIncludesHeadersQueueAndCurrentFrame()
    {
        var driver = new Driver(0x1A2C, 0x151D, clock);
        Assert.Equal(33554432, Codec.MaxBufferedBytes);
        byte[] large = new byte[4096 * 2731 * 3];
        Assert.Throws<InvalidDataException>(() => driver.TryEnqueue(Command.LiveFrame, 4096, 2731, large));
        Assert.Throws<InvalidDataException>(() => Codec.Encode(Command.LiveFrame, 65535, 65535, []));
        const int size = 4096 * 1500 * 3;
        Assert.True(driver.TryEnqueue(Command.LiveFrame, 4096, 1500, large.AsSpan(0, size)));
        Assert.False(driver.TryEnqueue(Command.LiveFrame, 4096, 1500, large.AsSpan(0, size)));
        Assert.True(driver.TryRender(out _, out _));
        Assert.False(driver.TryEnqueue(Command.LiveFrame, 4096, 1500, large.AsSpan(0, size)));
        Assert.Equal(size + Codec.HeaderSize, driver.BufferedBytes);
        driver.ReleasePreview();
        Assert.Equal(0, driver.BufferedBytes);
        Assert.True(driver.TryEnqueue(Command.LiveFrame, 4096, 1500, large.AsSpan(0, size)));
        Assert.False(driver.TryRender(out _, out _));
        Assert.True(Enqueue(driver));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void SleepBlacksPreviewAndDiscardsPendingFrames(bool competitive, bool locked)
    {
        var driver = new Driver(0x0DB0, 0x84DF, clock);
        Assert.True(Enqueue(driver));
        Assert.True(Enqueue(driver));
        Assert.True(driver.TryRender(out _, out _));
        driver.SetSession(competitive, locked);
        Assert.True(driver.IsBlack);
        Assert.Equal(new byte[3], driver.PreviewRgb24.ToArray());
        Assert.Equal(0, driver.BufferedBytes);
        Assert.False(Enqueue(driver));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(driver.TryRender(out _, out _));
        driver.SetSession(false, false);
        Assert.False(driver.IsBlack);
        Assert.True(driver.PreviewRgb24.IsEmpty);
        Assert.False(driver.TryRender(out _, out _));
        Assert.True(Enqueue(driver));
    }
}
