using System.Text.Json;
using UniHub.Adapter.MagneticKeyboard;

namespace UniHub.Tier2.Tests;

public sealed class KeyboardHidTests
{
    [Fact]
    public void ReferenceTlcInventoryDistinguishesWiredControlAndLamp()
    {
        var sample = Samples.Load("MagneticKeyboard", "reference-keyboard.json");
        var endpoints = JsonSerializer.Deserialize<Endpoint[]>(sample)!;
        var wired = endpoints.Where(e => e.Pid == 0x1C7D).ToArray();
        Assert.Equal(8, wired.Length);
        Assert.Equal(4, wired.Select(e => e.Interface).Distinct().Count());
        var control = Assert.Single(wired, Probe.ControlCandidate);
        var lamp = Assert.Single(endpoints, Probe.LampCandidate);
        Assert.False(Probe.ControlCandidate(control with { InputBytes = 64 }));
        Assert.False(Probe.LampCandidate(lamp with { FeatureBytes = 50 }));
        Assert.False(Probe.LampCandidate(lamp with { Interface = 3 }));
    }
}
