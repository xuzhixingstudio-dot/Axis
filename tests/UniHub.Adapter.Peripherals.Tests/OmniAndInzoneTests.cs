using H = UniHub.Adapter.HeadsetHid;
using UniHub.Adapter.MagneticKeyboard;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class OmniAndInzoneTests
{
    [Fact]
    public void OnlyBatteryGetWithValidTransactionAndChecksumPasses()
    {
        var query = H.Codec.BatteryQuery(2);
        Assert.Equal("020C0100FC0896C34104010200A1", Convert.ToHexString(query[..14]));
        Assert.True(H.Codec.IsBatteryQuery(query));
        Assert.True(H.Codec.ValidFrame(query));
        Assert.False(H.Codec.IsBatteryQuery(H.Codec.EncodeBalance(50, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => H.Codec.BatteryQuery(1));
        for (int i = 0; i < query.Length; i++)
        {
            var changed = query.ToArray();
            changed[i] ^= 1;
            Assert.False(H.Codec.IsBatteryQuery(changed));
        }
    }

    [Fact]
    public void RejectsBatteryNotificationsStaleTransactionsAndBadChecksums()
    {
        var reply = H.Codec.EncodeBatterySample(new Battery(91, true), 512);
        Assert.Equal(new Battery(91, true), H.Codec.BatteryReply(reply, 512));
        Assert.Throws<InvalidDataException>(() => H.Codec.BatteryReply(reply, 2));
        reply[10] += 16;
        reply[15] += 16;
        Assert.True(H.Codec.ValidFrame(reply));
        Assert.Throws<InvalidDataException>(() => H.Codec.BatteryReply(reply, 512));
        reply[10] -= 16;
        Assert.Throws<InvalidDataException>(() => H.Codec.BatteryReply(reply, 512));
    }

    private sealed class Lamp : IOmniLamp
    {
        public LampState State = new(81, true, false, "Keyboard", true);
        public List<uint> Writes = [];
        public bool LoseOwnership;
        public LampState Read() => State;
        public bool Enabled { set => State = State with { IsEnabled = value }; }
        public void SetColor(uint rgb)
        {
            Writes.Add(rgb);
            if (LoseOwnership) State = State with { IsAvailable = false };
        }
    }

    [Theory]
    [InlineData(@"\\?\HID#VID_0B05&PID_1ACE&MI_04#x", true)]
    [InlineData(@"\\?\hid#vid_0b05&pid_1ace&mi_04#x", true)]
    [InlineData(@"\\?\HID#VID_0B05&PID_1ACE&MI_03#x", false)]
    [InlineData(@"\\?\HID#VID_0B05&PID_1C7D&MI_04#x", false)]
    public void KeepsLegacyOmniIdentity(string path, bool match) => Assert.Equal(match, OmniLighting.IsOmni(path));

    [Fact]
    public async Task ColorBlackoutAndRelease()
    {
        using var driver = new OmniLighting();
        var lamp = new Lamp { State = new(120, true, false, "Strip", true) };
        Assert.True(OmniLighting.Matches(@"\\?\HID#VID_1234&PID_9876#strip"));
        Assert.False(OmniLighting.Matches(@"\\?\HID#VID_0451&PID_ACE1#blocked"));
        Assert.Equal(lamp.State, await driver.PullAsync(() => Task.FromResult<IOmniLamp?>(lamp)));
        Assert.Empty(lamp.Writes);
        Assert.True(driver.SetColor(0x123456));
        Assert.True(driver.Current!.IsEnabled);
        Assert.True(driver.Blackout());
        Assert.Equal([0x123456u, 0u], lamp.Writes);
        driver.Release();
        Assert.False(lamp.State.IsEnabled);
        Assert.False(driver.Blackout());
        driver.SetMaintenance(true);
        bool opened = false;
        Assert.Null(await driver.PullAsync(() =>
        {
            opened = true;
            return Task.FromResult<IOmniLamp?>(lamp);
        }));
        Assert.False(opened);
    }

    [Fact]
    public async Task UnavailableAndWrongCountNeverWrite()
    {
        using var driver = new OmniLighting();
        var lamp = new Lamp { State = new(81, false, true, "Keyboard", true) };
        await driver.PullAsync(() => Task.FromResult<IOmniLamp?>(lamp));
        Assert.False(driver.Blackout());
        Assert.Contains("个性化 → 动态光效", driver.Notice);
        lamp.State = lamp.State with { IsAvailable = true, LampCount = 0 };
        Assert.False(driver.Blackout());
        driver.Pause();
        Assert.True(lamp.State.IsEnabled);
        Assert.Empty(lamp.Writes);
    }

    [Fact]
    public async Task LosingAvailabilityDuringWriteLatchesReadOnly()
    {
        using var driver = new OmniLighting();
        var lamp = new Lamp { LoseOwnership = true };
        await driver.PullAsync(() => Task.FromResult<IOmniLamp?>(lamp));
        Assert.False(driver.Blackout());
        lamp.State = lamp.State with { IsAvailable = true };
        await driver.PullAsync(() => Task.FromResult<IOmniLamp?>(lamp));
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.Equal(Access.Read, driver.Access);
        Assert.False(driver.Blackout());
        Assert.Single(lamp.Writes);
    }
}
