using System.Text;
using UniHub.Adapter.MagneticKeyboard;
using UniHub.Shared;

namespace UniHub.Tier2.Tests;

public sealed class KeyboardTests
{
    private static byte[] Sample => Samples.Load("MagneticKeyboard", "magnetic-kb-sample.json");
    private static readonly HidDescriptor Wired = new(0x0B05, 0x1C7D, 0, 1, 6);
    private static readonly HidDescriptor Omni = new(0x0B05, 0x1ACE, 4, 0x0059, 1);

    [Fact]
    public void OmniRequiresExactLampArrayAndObservesWindowsOwnership()
    {
        var driver = new Driver(Omni, true);
        Assert.Equal(DeviceKind.OmniLampArray, driver.Device.Kind);
        Assert.Equal(LightingOwner.WindowsDynamicLighting, driver.Device.Lighting);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Throws<InvalidOperationException>(() => driver.Read(Sample));
        Assert.Equal(LightingOwner.Unclaimed, new Driver(Omni, false).Device.Lighting);
        Assert.Equal(LightingOwner.Unknown, new Driver(Omni).Device.Lighting);
        Assert.Null(Probe.Identify(Omni with { Interface = 3 }));
        Assert.Null(Probe.Identify(Omni with { UsagePage = 1 }));
        Assert.Null(Probe.Identify(Omni with { Usage = 2 }));
        Assert.Null(Probe.Identify(Wired with { Vendor = 0 }));
    }

    [Fact]
    public void WiredCapabilitiesAreReadOnlyWithPerKeyOverrides()
    {
        var slots = new Driver(Wired).Read(Sample);
        Assert.All(slots, slot =>
        {
            Assert.Equal(2, slot.Tier);
            Assert.Equal(Access.Read, slot.Access);
        });
        var trigger = Assert.IsType<RapidTrigger>(slots[0].Value);
        Assert.True(trigger.SocdEnabled);
        Assert.True(trigger.Settings.Enabled);
        Assert.Equal(0.5m, trigger.Settings.For(Key.W, Zone.Main).Actuation);
        Assert.Equal(1.5m, trigger.Settings.For(Key.A, Zone.Main).Actuation);
        Assert.Equal(Key.B, Assert.IsType<OnboardRemap>(slots[1].Value).Bindings[new(1, Key.A)]);
        Assert.Equal(0xFF0000u, Assert.IsType<Rgb>(slots[2].Value).Colors[Zone.Main]);
    }

    [Fact]
    public void ProfileRoundTripsWithoutSocdAndResetCanOnlyDisable()
    {
        var snapshot = Codec.DecodeSnapshot(Sample);
        var encoded = Codec.EncodeProfile(snapshot.Profile);
        Assert.DoesNotContain("socd", Encoding.UTF8.GetString(encoded), StringComparison.OrdinalIgnoreCase);
        var decoded = Codec.DecodeProfile(encoded);
        Assert.True(snapshot.Profile.Trigger.SameValues(decoded.Trigger));
        Assert.Equal(snapshot.Profile.Bindings.ToArray(), decoded.Bindings.ToArray());
        Assert.Equal(snapshot.Profile.LockWin, decoded.LockWin);
        Assert.Equal(snapshot.Profile.Colors, decoded.Colors);
        Assert.Equal(snapshot.Profile.Brightness, decoded.Brightness);
        Assert.Equal("""{"socdEnabled":false}""", Encoding.UTF8.GetString(Codec.EncodeSocdReset(new())));
    }

    [Theory]
    [InlineData("socdEnabled")]
    [InlineData("dks")]
    [InlineData("macro")]
    public void UnknownProfileFieldsAreRejected(string field)
    {
        var json = Encoding.UTF8.GetString(Codec.EncodeProfile(Codec.DecodeSnapshot(Sample).Profile));
        var invalid = Encoding.UTF8.GetBytes("{\"" + field + "\":true," + json[1..]);
        Assert.Throws<System.Text.Json.JsonException>(() => Codec.DecodeProfile(invalid));
    }

    [Fact]
    public void RejectsInvalidTravelColorAndDuplicateBinding()
    {
        var profile = Codec.DecodeSnapshot(Sample).Profile;
        var invalid = profile.Trigger with { Default = profile.Trigger.Default with { TopDeadZone = 2 } };
        Assert.Throws<InvalidDataException>(() => Codec.EncodeProfile(profile with { Trigger = invalid }));
        Assert.Throws<InvalidDataException>(() => Codec.EncodeProfile(profile with { Brightness = 101 }));
        Assert.Throws<InvalidDataException>(() => Codec.EncodeProfile(profile with
        {
            Bindings = [profile.Bindings[0], profile.Bindings[0]]
        }));
    }
}
