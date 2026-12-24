using System.Collections.Immutable;
using System.Text.Json;
using UniHub.Adapter.WindowsDisplay;

namespace UniHub.Adapter.Session.Tests;

public sealed class DisplayTests
{
    private sealed record Fixture(string[] VirtualAdapters, DisplaySample[] Displays);
    private static readonly Output Panel = new("panel", "Monitor", "DISPLAY1", true, false,
        2560, 1440, 0, 0, 479.989, true, false);
    private static readonly Reading[] Values = [new(0x10, 25, 100), new(0x12, 30, 100),
        new(0x60, 15, 255), new(0x62, null, null), new(0xD6, 1, 255)];
    private static readonly Dictionary<byte, ImmutableArray<int>> Approved = new()
    {
        [0x10] = [], [0x12] = [], [0x60] = [15, 17], [0xD6] = []
    };

    private static Driver Simulate(Func<string, byte, int, Reading?> send) =>
        new(() => [Panel], () => [new(Panel, Values)], send);

    [Fact]
    public void AllowChangesOnlyWhenWindowsChoosesModes()
    {
        Assert.Equal(0x400u, DisplayConfig.ConfigurationFlags(null) & 0x400u);
        Assert.Equal(0u, DisplayConfig.ConfigurationFlags(Array.Empty<int>()) & 0x400u);
    }

    [Fact]
    public void FixtureDistinguishesInactiveTvVirtualAdapterAndActualProbeReplies()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "display-topology-ddc.json"));
        Assert.DoesNotContain("DISPLAY#", json);
        var sample = JsonSerializer.Deserialize<Fixture>(json)!;
        Assert.Contains(sample.VirtualAdapters, name => Codec.IsVirtual(name, 0));
        var active = Assert.Single(sample.Displays, d => d.Output.Primary);
        Assert.Equal(2560, active.Output.Width);
        Assert.Equal(1440, active.Output.Height);
        Assert.True(active.Output.HdrSupported);
        Assert.False(active.Output.HdrEnabled);
        Assert.Equal(Codec.Features.Keys.Order(), active.Ddc.Select(v => v.Code));
        Assert.All(active.Ddc, value => Assert.NotNull(value.Value));
        var tv = Assert.Single(sample.Displays, d => !d.Output.Active);
        Assert.Null(tv.Output.HdrEnabled);
        Assert.Empty(tv.Ddc);
        var topology = Codec.Topology(sample.Displays.Select(d => d.Output).ToArray());
        Assert.Equal(active.Output.Id, topology.Layout.Primary);
        Assert.Equal(480, topology.Outputs.Single(o => o.Id == active.Output.Id).Hz);
        Assert.False(topology.Layout.Screens[tv.Output.Id].Enabled);
    }

    [Theory]
    [InlineData("GameViewer", 0, true)]
    [InlineData("Generic Monitor", 17, true)]
    [InlineData("Monitor", 5, false)]
    public void VirtualScreenIsTopologyOnly(string model, uint technology, bool isVirtual)
    {
        var output = Panel with { Model = model, Virtual = Codec.IsVirtual(model, technology) };
        var driver = new Driver(() => [output], () => [new(output, Values)], (_, _, _) => throw new Exception());
        Assert.Single(driver.Read().Outputs);
        Assert.Equal(isVirtual, driver.OpenDdc(output.Id, Approved).Read().Items.IsEmpty);
    }

    [Fact]
    public void InactiveClonedOrUnnamedSourcesAreNotDdcTargets()
    {
        Assert.False(Codec.CanProbe(Panel with { Active = false }, [Panel]));
        Assert.False(Codec.CanProbe(Panel, [Panel, Panel with { Id = "clone" }]));
        Assert.False(Codec.CanProbe(Panel with { Source = "" }, [Panel]));
    }

    [Fact]
    public void ApprovalIsPerCodeWithExplicitDiscreteOptions()
    {
        var driver = Simulate((id, code, value) =>
        {
            Assert.Equal(Panel.Id, id);
            Assert.Equal(0x60, code);
            Assert.Equal(17, value);
            return new(code, value, 255);
        });
        var session = driver.OpenDdc(Panel.Id);
        Assert.All(session.Read().Items.Values, v => Assert.Equal(Access.Read, v.Access));
        Assert.Equal(Outcome.Locked, session.Apply(new(0x10, 40)));
        Assert.Same(session, driver.OpenDdc(Panel.Id, Approved));
        Assert.Equal(Outcome.Invalid, session.Apply(new(0x10, 101)));
        Assert.Equal(Outcome.Invalid, session.Apply(new(0x10, -1)));
        Assert.Equal(Outcome.NotFound, session.Apply(new(0x62, 10)));
        Assert.Equal(Outcome.NotFound, session.Apply(new(0xff, 30)));
        Assert.Equal(Outcome.Locked, session.Apply(new(0xD6, 4)));
        Assert.Equal(Outcome.Invalid, session.Apply(new(0x60, 16)));
        Assert.Equal(Outcome.Applied, session.Apply(new(0x60, 17)));
        Assert.Equal(17, session.Read().Items[0x60].Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(38)]
    [InlineData(41)]
    public void MismatchOrMissingReadbackLatchesOnlyThatCodeAcrossPulls(int? result)
    {
        int attempts = 0;
        var driver = Simulate((_, code, value) =>
        {
            if (code == 0x12) return new(code, value, 100);
            attempts++;
            return result == null ? null : new(code, result, 100);
        });
        var session = driver.OpenDdc(Panel.Id, Approved);
        Assert.Equal(Outcome.ReadbackMismatch, session.Apply(new(0x10, 40)));
        var item = session.Read().Items[0x10];
        Assert.Equal(Health.Degraded, item.Health);
        Assert.Equal(Access.Read, item.Access);
        Assert.Equal(result ?? 25, item.Value);
        Assert.Equal(Outcome.Locked, session.Apply(new(0x10, 30)));
        Assert.Equal(Outcome.Locked, driver.OpenDdc(Panel.Id, Approved).Apply(new(0x10, 30)));
        Assert.Equal(1, attempts);
        Assert.Equal(Outcome.Applied, session.Apply(new(0x12, 40)));
        Assert.Equal(40, session.Read().Items[0x12].Value);
    }

    [Fact]
    public void TransportExceptionFailsClosed()
    {
        var session = Simulate((_, _, _) => throw new IOException()).OpenDdc(Panel.Id, Approved);
        Assert.Throws<IOException>(() => session.Apply(new(0x10, 30)));
        Assert.Equal(Health.Degraded, session.Read().Items[0x10].Health);
        Assert.Equal(Outcome.Locked, session.Apply(new(0x10, 30)));
    }
}
