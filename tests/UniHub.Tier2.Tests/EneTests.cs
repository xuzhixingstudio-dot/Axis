using UniHub.Adapter.OpenRgbBridge;
using UniHub.Shared;

namespace UniHub.Tier2.Tests;

public sealed class EneTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(8)]
    public void SparseAddressesAndHotSwapDoNotReuseBaselines(int count)
    {
        var bus = new Bus { Count = count, Sparse = count == 2 };
        bus.Frames = [.. bus.Frames, .. bus.Frames];
        var before = bus.Frames.ToArray();
        var memory = new EneMemory();
        Assert.Equal(count, memory.Run(bus, new(MemoryAction.Read)).Item2!.Count);
        Assert.Equal(Outcome.Invalid, memory.Run(bus, new(MemoryAction.Off, Dimm: count + 1)).Item1);
        Assert.Equal(Outcome.Applied, memory.Run(bus, new(MemoryAction.Rainbow, Dimm: count)).Item1);
        Assert.Equal(5, bus.Frames[count == 2 ? 2 : count - 1].Mode);
        Assert.Equal(Outcome.Applied, memory.Run(bus, new(MemoryAction.Restore)).Item1);
        Assert.Equal(before, bus.Frames);
        if (count != 2) return;
        bus.Sparse = false;
        Assert.Equal(Outcome.Locked, memory.Run(bus, new(MemoryAction.Off)).Item1);
        Assert.Equal(2, bus.Writes);
    }

    private sealed class Bus : IEneBus
    {
        internal int Count = 4, Writes;
        internal bool Mismatch, Sparse;
        internal EneFrame[] Frames = [.. Enumerable.Range(0, 4).Select(i =>
            new EneFrame(0, (byte)i, 1, 0, string.Concat(Enumerable.Range(i, 24).Select(n => n.ToString("X2")))))];
        public bool Matches(int address) => Sparse ? address is 0x70 or 0x72 : address - 0x70 < Count;
        public EneFrame ReadFrame(int address) => Frames[address - 0x70];
        public void WriteFrame(int address, EneFrame frame)
        {
            Writes++;
            if (!Mismatch) Frames[address - 0x70] = frame;
        }
    }

    [Fact]
    public void PipeRequestTargetsOneModuleAndValidatesBeforeWriting()
    {
        var bus = new Bus();
        var before = bus.Frames.ToArray();
        var memory = new EneMemory();
        Assert.Equal(Outcome.Applied, memory.Run(bus, new(MemoryAction.Read)).Item1);
        var result = memory.Run(bus, new(MemoryAction.ColorCycle, Speed: 4, Dimm: 2));
        Assert.Equal(Outcome.Applied, result.Item1);
        Assert.Equal(4, result.Item2!.Modules.Length);
        Assert.Equal(new DimmLight(2, "色彩循环", null, 4), result.Item2.Modules[1]);
        foreach (int i in new[] { 0, 2, 3 }) Assert.Equal(before[i], bus.Frames[i]);
        Assert.Equal(Outcome.Invalid, memory.Run(bus, new(MemoryAction.Rainbow, Speed: 5)).Item1);
        Assert.Equal(Outcome.Invalid, memory.Run(bus, new(MemoryAction.Off, Dimm: 0)).Item1);
        Assert.Equal(Outcome.Invalid, memory.Run(bus, new(MemoryAction.Restore, Dimm: 1)).Item1);
        Assert.Equal(1, bus.Writes);
        Assert.Equal(Outcome.Applied, memory.Run(bus, new(MemoryAction.Restore)).Item1);
        Assert.Equal(before, bus.Frames);
    }

    [Fact]
    public void OnlyVerifiedAddressesAndVolatileRegisters()
    {
        for (int i = -1; i <= 256; i++)
            if (i is >= 0x70 and <= 0x77) Piix.Check(i);
            else Assert.Throws<ArgumentOutOfRangeException>(() => Piix.Check(i));
        var frame = new Bus().Frames[0].Target(new(MemoryAction.Static, 0x10B981));
        Assert.Equal(0x10B981u, frame.Color);
        Assert.Equal("1081B9", frame.Rbg[..6]);
        var writes = frame.Writes().ToArray();
        Assert.Equal(26, writes.Length);
        Assert.Equal(Enumerable.Range(0x8160, 24), writes.Take(24).Select(w => w.Register));
        Assert.Equal((0x8021, (byte)1), writes[^2]);
        Assert.Equal((0x80A0, (byte)1), writes[^1]);
    }

    [Fact]
    public void FullRoundtripPreservesEachLedAndStopsOnMismatch()
    {
        var bus = new Bus();
        var before = bus.Frames.ToArray();
        var driver = new EneMemory();
        Outcome Send(MemoryAction action) => driver.Run(bus, new(action)).Item1;
        Assert.Equal(Outcome.Locked, Send(MemoryAction.Off));
        Assert.Equal(Outcome.Applied, Send(MemoryAction.Read));
        Assert.Equal(Outcome.Applied, Send(MemoryAction.Breathing));
        Assert.All(bus.Frames, f => Assert.Equal(2, f.Mode));
        bus.Mismatch = true;
        Assert.Equal(Outcome.ReadbackMismatch, Send(MemoryAction.Rainbow));
        Assert.Equal(5, bus.Writes);
        Assert.True(driver.Run(bus, new(MemoryAction.Read)).Item2!.Degraded);
        Assert.Equal(Outcome.Locked, Send(MemoryAction.Off));
        bus.Mismatch = false;
        Assert.Equal(Outcome.Applied, Send(MemoryAction.Retry));
        Assert.Equal(Outcome.Applied, Send(MemoryAction.Rainbow));
        Assert.All(bus.Frames, f => Assert.Equal(5, f.Mode));
        Assert.Equal(Outcome.Applied, Send(MemoryAction.Restore));
        Assert.Equal(before, bus.Frames);
        bus.Count = 3;
        Assert.False(driver.Run(bus, new(MemoryAction.Read)).Item2!.Writable);
        Assert.Equal(Outcome.Locked, Send(MemoryAction.Off));
        Assert.Equal(13, bus.Writes);
    }
}
