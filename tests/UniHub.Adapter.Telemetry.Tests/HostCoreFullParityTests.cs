using System.Runtime.CompilerServices;
using System.Text.Json;
using UniHub.Adapter.NvidiaGpu;
using UniHub.Adapter.PlatformSensors;
using Gpu = UniHub.Adapter.NvidiaGpu;

namespace UniHub.Adapter.Telemetry.Tests;

public sealed class HostCoreFullParityTests
{
    [Fact]
    public void ZeroRpmRequiresRealTachometerAndPolicy()
    {
        Assert.Equal(FanMotion.AutoStopped, Gpu.Codec.Motion(0, FanPolicy.Automatic));
        Assert.Equal(FanMotion.ManualStopped, Gpu.Codec.Motion(0, FanPolicy.Manual));
        Assert.Equal(FanMotion.AutoRunning, Gpu.Codec.Motion(710, FanPolicy.Automatic));
        Assert.Equal(FanMotion.Unknown, Gpu.Codec.Motion(null, FanPolicy.Automatic));
        Assert.Equal(FanMotion.Unknown, Gpu.Codec.Motion(0, null));
        var sample = new Gpu.Sample(GraphicsMHz: 300, MemoryMHz: 810, FanRpm: 0, Policy1: FanPolicy.Automatic,
            Fan2: 690, Policy2: FanPolicy.Manual, Policy3: FanPolicy.Automatic);
        var metrics = Assert.IsType<Shared.Telemetry>(Gpu.Codec.Decode(sample).Value).Metrics.ToDictionary(m => m.Key);
        Assert.Equal(300, metrics["clock"].Value);
        Assert.Equal(810, metrics["memoryClock"].Value);
        Assert.Equal("自动 · 零转速", metrics["fanPolicy1"].Status);
        Assert.Equal("手动 · 运行", metrics["fanPolicy2"].Status);
        Assert.Equal("自动 · 转速未知", metrics["fanPolicy3"].Status);
        Assert.False(metrics.ContainsKey("fan3"));
    }

    [Fact]
    public void NonDdcProbeAllowsOnlyExactBoardAndFourSevenBitAddresses()
    {
        Assert.True(AorusRgbProbe.Matches(0x2B8710DE, 0x41881458));
        Assert.False(AorusRgbProbe.Matches(0x2B8710DE, 0x41891458));
        Assert.False(AorusRgbProbe.Matches(0x2B8510DE, 0x41881458));
        for (int a = -1; a <= 256; ++a)
        {
            if (a is 0x47 or 0x62 or 0x63 or 0x71) Assert.Equal(a * 2, AorusRgbProbe.WireAddress(a));
            else Assert.Throws<ArgumentOutOfRangeException>(() => AorusRgbProbe.WireAddress(a));
        }
    }

    private sealed class ThermalDevice : INvmlDevice
    {
        internal AcousticTarget? Range = new(65, 79, 85);
        internal readonly List<uint> Writes = [];
        internal bool Mismatch;
        public AcousticTarget? Acoustic() => Range;
        public void SetAcoustic(uint value)
        {
            Writes.Add(value);
            Range = Range! with { Current = Mismatch && value != 79 ? value + 1 : value };
        }
        public uint MaxTemperature => 90;
        public uint Temperature() => 40;
        public uint FanCount => 0;
        public NvmlPower Power() => new(600000, 400000, 600000, 600000);
        public NvmlFan Fan(uint index) => throw new NotSupportedException();
        public uint Target(uint index) => throw new NotSupportedException();
        public void SetSpeed(uint index, uint percent) => throw new NotSupportedException();
        public void SetPower(uint value) => throw new NotSupportedException();
        public void DefaultFan(uint index) => throw new NotSupportedException();
        public void AutomaticPolicy(uint index) => throw new NotSupportedException();
        public void Dispose() { }
    }

    [Fact]
    public void ClampToLiveRangeAndRestoreOriginalAcousticTargetOnSuspend()
    {
        var device = new ThermalDevice();
        using var control = new NvmlControl(device, TimeProvider.System);
        Assert.Empty(device.Writes);
        Assert.True(control.SetTemperatureTarget(-1).Success);
        device.Range = new(65, 65, 82);
        Assert.True(control.SetTemperatureTarget(150).Success);
        Assert.True(control.HasOverrides);
        control.OnSystemPowerSuspendOrShutdown();
        Assert.False(control.HasOverrides);
        Assert.Equal([65u, 82u, 79u], device.Writes);
    }

    [Fact]
    public void BadAcousticReadbackReleasesAndLatches()
    {
        var device = new ThermalDevice { Mismatch = true };
        using var control = new NvmlControl(device, TimeProvider.System);
        var result = control.SetTemperatureTarget(77);
        Assert.Equal(ControlStatus.ReadbackMismatch, result.Status);
        Assert.Contains("78", result.Message);
        Assert.Equal(Access.Read, control.Access);
        Assert.Equal([77u, 79u], device.Writes);
        Assert.False(control.HasOverrides);
    }

    [Fact]
    public void UnsupportedOrInconsistentAcousticRangeIsNeverWritable()
    {
        foreach (var range in new AcousticTarget?[] { null, new(0, 75, 80), new(75, 74, 80), new(65, 79, 91) })
        {
            var device = new ThermalDevice { Range = range };
            using var control = new NvmlControl(device, TimeProvider.System);
            Assert.Null(control.Initial.Acoustic);
            Assert.Equal(ControlStatus.ReadOnly, control.SetTemperatureTarget(70).Status);
            Assert.Empty(device.Writes);
        }
    }

    [Fact]
    public void LiveMonitorHasAllSixteenChannelsWithoutAssumingFlowWiring()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "fixtures", "nct6687-monitor-live.json")));
        foreach (var row in doc.RootElement.GetProperty("log").EnumerateArray())
        {
            var bytes = Convert.FromHexString(row.GetProperty("temperatures_100_11F").GetString()! +
                row.GetProperty("voltages_120_13F").GetString() + row.GetProperty("tach_140_15F").GetString());
            Assert.Equal(96, bytes.Length);
            var sensors = Nct6687ReadOnlyCodec.Decode(bytes, 6);
            Assert.Equal(16, sensors.Count(s => s.Kind == "Fan"));
            Assert.Equal(["CPU Fan", "Pump Fan", "System Fan #2"],
                sensors.Where(s => s.Kind == "Fan" && s.Value > 0).Select(s => s.Name));
            Assert.DoesNotContain(sensors, s => s.Name is "W_FLOW" or "T_SENSOR");
        }
    }

    [Fact]
    public void LiveDimmFramesVerifyEachSlotSpeedAndBaseline()
    {
        static string Adapter([CallerFilePath] string file = "") =>
            Path.GetFullPath("../../src/adapters/UniHub.Adapter.OpenRgbBridge", Path.GetDirectoryName(file)!);
        if (!Directory.Exists(Adapter())) return; // Optional adapter, no cross-plugin assembly reference.
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Adapter(), "fixtures", "ene-ddr5-full-modes-live.json")));
        var stages = doc.RootElement.GetProperty("log").EnumerateArray()
            .ToDictionary(r => r.GetProperty("stage").GetString()!, r => r.GetProperty("frames"));
        Assert.True(JsonElement.DeepEquals(stages["baseline"], stages["restored"]));
        string[] pixels = ["2288CC", "A9FFC9", "FA36AD", "CFB06B"];
        string[] colors = ["22CC88", "A9C9FF", "FAAD36", "CF6BB0"];
        for (int i = 0; i < 4; ++i)
        {
            var frames = stages[$"DIMM {i + 1} #{colors[i]}"];
            for (int j = 0; j < 4; ++j)
                Assert.Equal(string.Concat(Enumerable.Repeat(j <= i ? pixels[j] : "1081B9", 8)),
                    frames[j].GetProperty("Rbg").GetString());
            Assert.Equal(1, stages["Static"][i].GetProperty("Mode").GetInt32());
            Assert.Equal(2, stages["Breathing"][i].GetProperty("Mode").GetInt32());
            Assert.Equal(4, stages["Color Cycle"][i].GetProperty("Mode").GetInt32());
            Assert.Equal(0, stages["Off"][i].GetProperty("Mode").GetInt32());
            for (int speed = 0; speed <= 4; ++speed)
            {
                var frame = stages[$"Rainbow speed {speed}"][i];
                Assert.Equal(5, frame.GetProperty("Mode").GetInt32());
                Assert.Equal(speed, frame.GetProperty("Speed").GetInt32());
            }
        }
    }
}

public partial class Nct6687PawnIoTests
{
    private static NctCurve FourPoints(NctSource source) =>
        new(source, [new(30, 40), new(50, 60), new(70, 80), new(90, 100)]);

    [Theory]
    [InlineData(0, 0x100)]
    [InlineData(1, 0x102)]
    [InlineData(2, 0x104)]
    [InlineData(3, 0x106)]
    public void SelectedEcSourceControlsDutyAndExpires(int source, int register)
    {
        var p = new Ports();
        var clock = new Clock();
        using var fan = clock.Open(p);
        p.Bytes[register] = 40;
        Assert.True(fan.SetFanCurve(FourPoints((NctSource)source)));
        Assert.Equal(128, p.Bytes[0xA28]);
        clock.Advance(1500);
        p.Bytes[register] = 70;
        Assert.True(fan.Refresh());
        Assert.Equal(204, p.Bytes[0xA28]);
        clock.Advance(2999);
        Assert.NotNull(fan.Original);
        clock.Advance(1);
        Assert.Null(fan.Original);
        Assert.Equal(0x10, p.Bytes[0xA00]);
        Assert.False(fan.Refresh());
    }

    [Fact]
    public void DelaysAreDirectionalAndResetInsideDeadband()
    {
        var clock = new Clock();
        var response = new NctCurveResponse(FourPoints(NctSource.System) with { StepUpMs = 500, StepDownMs = 2000 });
        Assert.Equal(60, response.Evaluate(50, clock));
        Assert.Equal(60, response.Evaluate(61, clock));
        clock.Advance(499);
        Assert.Equal(60, response.Evaluate(61, clock));
        clock.Advance(1);
        Assert.Equal(71, response.Evaluate(61, clock));
        Assert.Equal(71, response.Evaluate(48, clock));
        clock.Advance(1999);
        Assert.Equal(71, response.Evaluate(60, clock));
        Assert.Equal(71, response.Evaluate(48, clock));
        clock.Advance(2000);
        Assert.Equal(58, response.Evaluate(48, clock));
        Assert.Equal(100, response.Evaluate(90, clock));
    }

    [Fact]
    public void PumpRequiresApprovalAndSafeNodesAndInvalidSourceReleases()
    {
        var p = new Ports();
        var clock = new Clock();
        using var fan = clock.Open(p, NctFan.Pump);
        var curve = FourPoints(NctSource.Vrm);
        p.Bytes[0x104] = 30;
        Assert.False(fan.SetFanCurve(curve));
        fan.ApprovePump();
        Assert.False(fan.SetFanCurve(curve with { Points = curve.Points.SetItem(0, new(30, 39)) }));
        Assert.False(fan.SetFanCurve(curve with { Source = (NctSource)4 }));
        Assert.False(fan.SetFanCurve(curve with { Points = curve.Points.RemoveAt(1) }));
        Assert.False(fan.SetFanCurve(curve with { StepDownMs = -1 }));
        Assert.Empty(p.Writes);
        Assert.True(fan.SetFanCurve(curve));
        Assert.Equal(102, p.Bytes[0xA29]);
        p.Bytes[0x104] = 0xff;
        Assert.False(fan.Refresh());
        Assert.Equal(0x10, p.Bytes[0xA00]);
        Assert.Equal(Access.Read, fan.Access);
    }
}
