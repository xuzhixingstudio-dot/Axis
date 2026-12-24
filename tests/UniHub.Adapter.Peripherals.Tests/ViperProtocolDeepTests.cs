using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using UniHub.Adapter.PointerHid;
using Keyboard = UniHub.Adapter.MagneticKeyboard.Codec;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class ViperProtocolDeepTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "viper-" + Guid.NewGuid().ToString("N"));
    private readonly List<byte[]> requests = [];
    private bool offline, ignoreSet, wrongId, primaryResponds, losePollingReadback;
    private int busy;
    private int sleep = 300;
    private byte rate = 8, threshold = 0x4D;
    private byte[] indicators = [1, 2, 3];
    private DpiTable table = new(1, [new(400, 401), new(1234, 50000)]);

    private Driver Create() => new(() => ([ProbeTests.Receiver], new ViperSession(
        frame => { Assert.True(Codec.ValidFrame(frame)); requests.Add(frame); return true; },
        Respond, ms => Assert.Equal(60, ms), () => { }, useV4Reports: true)), directory);

    private bool Respond(byte[] frame)
    {
        requests[^1].CopyTo(frame, 0);
        if (offline) { frame[1] = 4; return true; }
        if (busy > 0) { busy--; frame[1] = 1; return true; }
        int cmd = frame[7] * 256 + frame[8];
        switch (cmd)
        {
            case 0x81: frame[9] = 1; break;
            case 0x82: break; // blank identity
            case 0x780: frame[10] = 128; break;
            case 0x784: break;
            case 0x485: Convert.FromHexString("0004D2C3500000").CopyTo(frame, 9); break;
            case 0xC0:
                if (frame[2] == 31 && !primaryResponds) { frame[1] = 4; return true; }
                Assert.Equal(primaryResponds ? 31 : 2, frame[2]);
                Assert.Equal(2, frame[6]);
                Assert.Equal(1, frame[9]);
                frame[10] = rate;
                break;
            case 0x486:
                var set = Codec.EncodeDpi(table);
                set.AsSpan(9, set[6]).CopyTo(frame.AsSpan(9));
                for (int i = 0; i < table.Stages.Length; i++) frame[12 + 7 * i]++;
                break;
            case 0x783: frame[9] = (byte)(sleep >> 8); frame[10] = (byte)sleep; break;
            case 0x781: frame[9] = threshold; break;
            case 0x701: if (!ignoreSet) threshold = frame[9]; break;
            case 0x795: indicators.CopyTo(frame, 9); break;
            case 0x715: if (!ignoreSet) indicators = frame[9..12]; break;
            case 0x406: if (!ignoreSet) table = Codec.DecodeDpi(frame); break;
            case 0x703: if (!ignoreSet) sleep = frame[9] * 256 + frame[10]; break;
            case 0x40:
                if (!ignoreSet) rate = frame[10];
                if (losePollingReadback) primaryResponds = false;
                break;
            default: throw new InvalidDataException();
        }
        frame[1] = 2;
        if (wrongId) frame[2] = 63;
        frame[89] = Codec.Xor(frame);
        return true;
    }

    [Fact]
    public void ExtraSettingsRequireAwakeReceiverAndIndependentReadback()
    {
        using var driver = Create();
        offline = true;
        driver.Pull(includeIndicators: true);
        Assert.DoesNotContain(requests, r => r[8] == 0x95);
        Assert.Equal(Outcome.Locked, driver.WriteThreshold(10));
        Assert.Equal(Outcome.Locked, driver.WriteIndicators(default));
        offline = false;
        var mouse = UniHub.Host.PeripheralReads.Mouse(driver);
        Assert.Equal(50000, mouse.Find<Dpi>()!.Y(1));
        Assert.Equal(1234, mouse.Find<Dpi>()!.Stages[1]);
        Assert.Equal(30, mouse.Find<LowBattery>()!.Percent);
        Assert.Equal(IndicatorMode.Connection, mouse.Find<ReceiverIndicators>()!.Middle);
        Assert.Equal(Access.ReadWrite, mouse.Capabilities[CapabilityId.ReceiverIndicators].Access);
        var target = new DongleIndicators(DongleIndicator.DpiStage, DongleIndicator.Off, DongleIndicator.Battery);
        Assert.Equal(Outcome.Invalid, driver.WriteThreshold(4));
        Assert.Equal(Outcome.Applied, driver.WriteThreshold(17));
        Assert.Equal(17, driver.LowBatteryPercent);
        Assert.Equal(Outcome.Applied, driver.WriteIndicators(target));
        Assert.Equal(target, driver.Indicators);
        ignoreSet = true;
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteIndicators(default));
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteThreshold(29));
        driver.Pull(includeIndicators: true);
        Assert.Equal(Access.Read, driver.IndicatorAccess);
        Assert.Equal(Access.Read, driver.ThresholdAccess);
        Assert.True(driver.Recheck(ViperSetting.Indicators));
        Assert.True(driver.Recheck(ViperSetting.Threshold));
        Assert.Equal(2, requests.Count(r => r[7] == 7 && r[8] == 0x15));
        Assert.Equal(2, requests.Count(r => r[7] == 7 && r[8] == 1));
    }

    [Fact]
    public void ReferenceLiveTimeoutsMatchExactlyAndPollRecoversWithoutAnySet()
    {
        offline = true;
        using var driver = Create();
        driver.Pull();
        using var sample = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            "fixtures", "viper-v4-live.json")));
        var reports = sample.RootElement.GetProperty("reports").EnumerateArray().ToArray();
        Assert.Equal(11, reports.Length);
        Assert.Equal(Convert.FromHexString(reports[0].GetProperty("request").GetString()!), Assert.Single(requests));
        Assert.Equal((byte)4, Assert.Single(driver.Readings).Status);
        foreach (var report in reports)
        {
            var request = Convert.FromHexString(report.GetProperty("request").GetString()!);
            var response = Convert.FromHexString(report.GetProperty("responses")[0].GetString()!);
            Assert.True(Codec.ValidFrame(request));
            Assert.Equal((byte)4, RazerHidCodec.Status(request, response));
            Assert.True(request[8] >= 0x80);
        }
        Assert.Null(driver.Stages);
        Assert.Null(driver.LowBatteryPercent);
        Assert.Equal(Outcome.Locked, driver.WriteSleep(300));
        Assert.Equal(WirelessState.Sleeping, driver.Presence.Wireless);
        requests.Clear();
        offline = false;
        busy = 5;
        driver.Poll();
        Assert.Equal(9, requests.Count);
        Assert.Equal(2, driver.Readings.Single(x => x.Query == Query.GetPollRate2).Transaction);
        Assert.Equal(1000, driver.Current?.Hz);
        Assert.Equal(300, driver.SleepSeconds);
        Assert.Equal(30, driver.LowBatteryPercent);
        Assert.Equal(new Battery(50, false), driver.Battery);
        Assert.Equal(WirelessState.Awake, driver.Presence.Wireless);
        Assert.True(ViperV4.Same(table, driver.Stages!));
        Assert.All(requests, r => Assert.True(r[8] >= 0x80));
        driver.Pause();
        driver.Poll();
        Assert.Null(driver.Stages);
        Assert.Null(driver.SleepSeconds);
        Assert.Equal(9, requests.Count);
    }

    [Fact]
    public void WriteStagesVerifiesEveryAxisAndTheActiveIndex()
    {
        using var driver = Create();
        driver.Pull();
        var target = new DpiTable(2, [new(100, 101), new(400, 500), new(800, 900), new(50000, 1600)]);
        requests.Clear();
        Assert.Equal(Outcome.Applied, driver.WriteStages(target));
        Assert.Equal(new byte[] { 0x86, 6, 0x86 }, requests.Select(r => r[8]));
        Assert.True(ViperV4.Same(target, driver.Stages!));
        Assert.Equal(target.Stages[2], driver.CurrentDpi);
        ignoreSet = true;
        var changed = target with { Stages = target.Stages.SetItem(0, new(100, 102)) };
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteStages(changed));
        Assert.True(driver.DpiLocked);
        Assert.True(ViperV4.Same(target, driver.Stages!));
    }

    [Fact]
    public void CorrelationAndOneBasedGetIndicesAreRequired()
    {
        var frame = ViperV4.Stages();
        frame[1] = 2;
        Convert.FromHexString("01010101064006400000").CopyTo(frame,9);
        frame[89] = Codec.Xor(frame);
        Assert.Equal(new DpiStage(1600,1600), Assert.Single(Codec.DecodeDpi(frame).Stages));
        foreach (var pos in new[] { 6, 9, 10, 11, 12, 18, 88 })
        {
            var corrupt = frame.ToArray();
            corrupt[pos] ^= 1;
            corrupt[89] = Codec.Xor(corrupt);
            Assert.Throws<InvalidDataException>(() => Codec.DecodeDpi(corrupt));
        }
        using var driver = Create();
        wrongId = true;
        driver.Pull();
        Assert.Single(requests);
        Assert.Equal(WirelessState.Unknown, driver.Presence.Wireless);
        Assert.Null(driver.Stages);
        Assert.Null(driver.SleepSeconds);
        Assert.Null(driver.Battery);
        Assert.Null(driver.Current);
        Assert.Equal(Outcome.Locked, driver.WriteSleep(300));
    }

    [Fact]
    public void NoSecondCounterAfterLostWriteReadback()
    {
        primaryResponds = losePollingReadback = true;
        using var driver = Create();
        driver.Pull();
        requests.Clear();
        Assert.Equal(Outcome.ReadbackMismatch, driver.Write(new(8000)));
        Assert.Equal(new byte[] { 31, 5, 31 }, requests.Select(r => r[2]));
        Assert.Equal(Health.Degraded, driver.PollingHealth);
        Assert.Equal(Access.Read, driver.Access);
    }

    [Fact]
    public void PreserveOtherStagesAndRequireFreshTableBeforeAnySet()
    {
        using var driver = Create();
        driver.Pull();
        Assert.Equal(Outcome.Applied, driver.WriteDpiXY(101, 50000));
        Assert.Equal(new DpiStage(101, 50000), driver.CurrentDpi);
        Assert.Equal(new DpiStage(400,401), table.Stages[0]);
        Assert.Equal(Outcome.Applied, driver.WriteStages(table with { ActiveIndex = 0 }));
        Assert.Equal(0, driver.Stages!.ActiveIndex);
        table = table with { ActiveIndex = 1 };
        requests.Clear();
        Assert.Equal(Outcome.Locked, driver.WriteDpiXY(800,800));
        Assert.Equal(0x86, Assert.Single(requests)[8]);
    }

    [Fact]
    public void PollingAndSleepHaveBoundedValuesAndIndependentReadback()
    {
        using var driver = Create();
        driver.Pull();
        requests.Clear();
        foreach (var invalid in new[] { -1, 0, 59, 61, 901, 960 })
            Assert.Equal(Outcome.Invalid, driver.WriteSleep(invalid));
        Assert.Empty(requests);
        foreach (int seconds in new[] { 60,300,600,900 })
        {
            Assert.Equal(Outcome.Applied, driver.WriteSleep(seconds));
            Assert.Equal(seconds, driver.SleepSeconds);
            Assert.Equal($"020703{seconds:X4}", Convert.ToHexString(requests[^2][6..11]));
        }
        foreach (int hz in Codec.Rates)
        {
            Assert.Equal(Outcome.Applied, driver.Write(new(hz)));
            Assert.Equal(hz, driver.Current?.Hz);
        }
    }

    [Theory]
    [InlineData(ViperSetting.Dpi)]
    [InlineData(ViperSetting.PollingRate)]
    [InlineData(ViperSetting.Sleep)]
    public void MismatchNeedsExplicitStableRecheckAndSeparateUserRetry(ViperSetting setting)
    {
        using var driver = Create();
        driver.Pull();
        Outcome Change() => setting switch
        {
            ViperSetting.Dpi => driver.WriteDpiXY(1200,1200),
            ViperSetting.PollingRate => driver.Write(new(8000)),
            _ => driver.WriteSleep(60)
        };
        ignoreSet = true;
        Assert.Equal(Outcome.ReadbackMismatch, Change());
        driver.Poll();
        Assert.Equal(Outcome.Locked, Change());
        requests.Clear();
        wrongId = true;
        Assert.False(driver.Recheck(setting));
        Assert.Equal(Outcome.Locked, Change());
        wrongId = false;
        Assert.True(driver.Recheck(setting));
        Assert.Equal(3, requests.Count);
        Assert.All(requests, r => Assert.True(r[8] >= 0x80));
        ignoreSet = false;
        Assert.Equal(Outcome.Applied, Change());
    }

    private static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(file,"../../.."));

    [Fact]
    public void FalchionSingleReadHasProfileFieldsButNoWriteAuthority()
    {
        using var sample = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root(),
            "src/adapters/UniHub.Adapter.MagneticKeyboard/fixtures/falchion-get-version.json")));
        var response = Convert.FromHexString(sample.RootElement.GetProperty("response").GetString()!);
        Assert.Equal((6,6), Keyboard.DecodeProfileStatus(response));
        var (count, current) = Keyboard.DecodeProfileStatus(response)!.Value;
        Assert.Equal("板载配置 6 / 6", new UniHub.Shared.ProfileSlot(current, count).Label);
        Assert.Null(Keyboard.DecodeProfileStatus(response[1..]));
        response[11] = 7;
        Assert.Null(Keyboard.DecodeProfileStatus(response));
        response[11] = 1;
        response[1] = 0x71;
        Assert.Null(Keyboard.DecodeProfileStatus(response));
    }

    [Fact]
    public void CaptureParserRejectsUnrelatedInputAndBulkAndDiffsWindowsAndWireLengths()
    {
        var start = new ProcessStartInfo("pwsh") { WorkingDirectory = Root(), UseShellExecute = false,
            RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-NonInteractive");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add("""
            . ./scripts/capture-falchion-protocol.ps1
            $s = [IO.MemoryStream]::new()
            $w = [IO.BinaryWriter]::new($s)
            $w.Write([Convert]::FromHexString('D4C3B2A1020004000000000000000000FFFF0000F9000000'))
            function Add-Transfer($data,$ep=2,$addr=9,$kind=1,$dir=0) {
                $h = [byte[]]::new(27+[int]($kind -eq 2))
                $h[0]=$h.Length; $h[16]=$dir; $h[17]=3; $h[19]=$addr; $h[21]=$ep; $h[22]=$kind; $h[23]=$data.Length
                if ($dir -and $kind -eq 2) {$h[27]=3}
                $w.Write([long]0); $w.Write([int]($h.Length+$data.Length)); $w.Write([int]($h.Length+$data.Length))
                $w.Write($h); $w.Write([byte[]]$data)
            }
            Add-Transfer ([Convert]::FromHexString('1201000200000040050B7D1C000000000001')) 128 9 2 1
            Add-Transfer ([Convert]::FromHexString('09021900010100803209040100010300000007050203400001')) 128 9 2 1
            $b=[byte[]]::new(64); $b[0]=0x51; $b[1]=0x54; $b[2]=1
            Add-Transfer $b 130 9 1 1
            Add-Transfer $b 2 10
            Add-Transfer $b 3
            Add-Transfer $b
            $b[2]=0
            Add-Transfer (,[byte]0 + $b)
            $b[1]=0x2C
            Add-Transfer ([Convert]::FromHexString('2109000201004000') + $b) 0 9 2
            $s.Position=0
            $rows=@(Parse-FalchionCapture $s 3 9 RT)
            if ($rows.Count -ne 2 -or $rows[1].diff.Count -ne 1 -or $rows[1].diff[0].offset -ne 3 -or
                $rows[1].diff[0].before -ne 1 -or $rows[1].diff[0].after -ne 0) { throw 'Unexpected diff' }
            $s.Position=0
            if (@(Parse-FalchionCapture $s 3 9 Color).Count -ne 1) { throw 'Control transfer missing' }
            $s.Position=0
            try { Parse-FalchionCapture $s 3 10 RT; throw 'Wrong address accepted' } catch [IO.InvalidDataException] {}
            $s.Position=$s.Length
            Add-Transfer ([byte[]]::new(128))
            $s.Position=0
            try { Parse-FalchionCapture $s 3 9 RT; throw 'Stream accepted' } catch [IO.InvalidDataException] {}
            exit 0
            """);
        using var process = Process.Start(start)!;
        Assert.True(process.WaitForExit(20000));
        Assert.True(process.ExitCode == 0, process.StandardError.ReadToEnd());
    }

    public void Dispose()
    {
        if (!Directory.Exists(directory)) return;
        foreach (string marker in Directory.EnumerateFiles(directory, "*.pending")) File.Delete(marker);
        Directory.Delete(directory);
    }
}
