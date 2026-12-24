using System.Text.Json;
using UniHub.Adapter.WindowsDisplay;
using Audio = UniHub.Adapter.WindowsAudio;

namespace UniHub.Adapter.Session.Tests;

public sealed class M10sInzoneParityTests
{
    private static readonly Output Panel = new("screen", "SDM27Q102*30", "DISPLAY1", true, false,
        2560, 1440, 0, 0, 480, true, false);
    private static Reading Parameter(byte code, int value, int max) => new(code, value, max) { Parameter = true };

    [Fact]
    public void ProbeAccountsForEveryCodeAndEachWritableMenuHasEvidence()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "fixtures", "m10s-full-vcp-probe.json")));
        var root = json.RootElement;
        var rows = root.GetProperty("get");
        var skipped = root.GetProperty("excluded").EnumerateArray().Select(v => v.GetString()).ToArray();
        Assert.Equal(Enumerable.Range(0, 256).Select(v => v.ToString("X2")),
            skipped.Concat(rows.EnumerateObject().Select(v => v.Name)).Order(StringComparer.Ordinal));
        foreach (string code in new[] { "04", "05", "08", "B0", "F0", "F4", "F6", "F8" })
            Assert.Contains(code, skipped);
        Assert.Equal(0, rows.GetProperty("DC")[2].GetInt32());
        Assert.DoesNotContain((byte)0xDC, M10sMenu.Codes);
        foreach (byte code in M10sMenu.Codes)
        {
            var key = code.ToString("X2");
            var row = rows.GetProperty(key);
            var sample = new Reading(code, row[0].GetInt32(), row[1].GetInt32()) { Parameter = row[2].GetInt32() == 1 };
            var control = M10sMenu.Control(sample, true)!;
            if (code is 0x51 or 0x60 or 0xD6 or 0xFF)
            {
                Assert.Equal(Access.Read, control.Access);
                Assert.False(M10sMenu.CanSet(code, control.Value));
                continue;
            }
            Assert.Equal(Access.ReadWrite, control.Access);
            if (code == 0x10) continue; // Earlier brightness verification.
            var trip = root.GetProperty("roundTrip").GetProperty(key);
            Assert.Equal(control.Value, trip[0].GetInt32());
            Assert.NotEqual(control.Value, trip[1].GetInt32());
            Assert.True(M10sMenu.CanSet(code, trip[1].GetInt32()));
            Assert.Equal(control.Value, trip[2].GetInt32());
            Assert.Equal(control.Value, trip[3].GetInt32());
        }
    }

    [Theory]
    [InlineData(0xE0, 0, 7, 8, 4)]
    [InlineData(0xFD, 2, 4, 3, 4)]
    [InlineData(0x8C, 50, 100, 40, 49)]
    [InlineData(0x14, 11, 255, 10, 5)]
    [InlineData(0xE3, 0, 7, 6, 7)]
    [InlineData(0x92, 0, 10, 1, 11)]
    public void TypedMenuEnforcesSparseEnumsAndHardwareStep(byte code, int current, int max, int next, int invalid)
    {
        int writes = 0;
        var ddc = new M10sDdc(() => [Panel], _ => [Parameter(code, current, max)], (_, c, v) =>
        {
            writes++;
            current = v;
            return Parameter(c, v, max);
        });
        Assert.Equal(Outcome.Invalid, ddc.Apply(Panel.Id, new(code, invalid)).Result);
        var reply = ddc.Apply(Panel.Id, new(code, next));
        Assert.Equal(Outcome.Applied, reply.Result);
        Assert.Equal(next, reply.Actual.Items[code].Value);
        Assert.Equal(1, writes);
    }

    [Fact]
    public void RequireStableBaselineSetParameterAndSdr()
    {
        int count = 0;
        var ddc = new M10sDdc(() => [Panel with { HdrEnabled = true }], _ =>
            [Parameter(0x12, ++count, 100), Parameter(0xE0, 0, 7),
             new(0xFD, 2, 4) { Parameter = false }, Parameter(0x92, 3, 255)], (_, _, _) => throw new Exception());
        Assert.Equal(Outcome.Locked, ddc.Apply(Panel.Id, new(0x12, 74)).Result);
        foreach (var code in new byte[] { 0xE0, 0xFD, 0x92 })
            Assert.Equal(Access.Read, ddc.Read(Panel.Id).Items[code].Access);
    }

    [Fact]
    public void MismatchRequiresExplicitRecheckAndOtherFieldsRemainAvailable()
    {
        int calls = 0;
        var ddc = new M10sDdc(() => [Panel], _ => [Parameter(0xFD, 2, 4), Parameter(0x90, 50, 100)],
            (_, c, v) => Parameter(c, ++calls == 1 ? 2 : v, 4));
        var result = ddc.Apply(Panel.Id, new(0xFD, 3));
        Assert.Equal(Outcome.ReadbackMismatch, result.Result);
        Assert.Contains("目标 3", Assert.Single(result.Actual.Diagnostics));
        Assert.Equal(Access.ReadWrite, ddc.Read(Panel.Id).Items[0x90].Access);
        Assert.Equal(Outcome.Locked, ddc.Apply(Panel.Id, new(0xFD, 3)).Result);
        Assert.Equal(Outcome.Applied, ddc.Retry(Panel.Id, new(0xFD, 3)).Result);
        Assert.Equal(2, calls);
    }

    private sealed class Ports : Audio.IAudioSession
    {
        internal Audio.AudioPort Mic = new("mic", "Microphone (INZONE H9 II - Chat)", Audio.Flow.Capture,
            70, false, false, false, false);
        internal List<string> Changes = [];
        internal bool Duplicate;
        public IReadOnlyList<Audio.AudioPort> Enumerate() => [Mic,
            new("speaker", "Genelec 9320", Audio.Flow.Playback, 55, false, true, true, true),
            .. Duplicate ? new[] { Mic with { Id = "another" } } : Array.Empty<Audio.AudioPort>()];
        public void SetVolume(string id, int volume) { Changes.Add(id); Mic = Mic with { Volume = volume }; }
        public void SetMute(string id, bool mute) { Changes.Add(id); Mic = Mic with { Muted = mute }; }
    }

    [Fact]
    public void MicControlChecksCaptureIdentityAndCannotSwitchDefault()
    {
        var ports = new Ports();
        var audio = new Audio.Driver(ports, new());
        Assert.Equal(Outcome.NotFound, audio.SetInzoneMicrophone("speaker", 50));
        Assert.Equal(Outcome.Applied, audio.SetInzoneMicrophone("mic", 69, true));
        Assert.Equal(69, audio.ReadInzoneMicrophone()!.Volume);
        Assert.True(ports.Mic.Muted);
        ports.Duplicate = true;
        Assert.Equal(Outcome.NotFound, audio.SetInzoneMicrophone("mic", 70));
        Assert.Equal(["mic", "mic"], ports.Changes);
    }

    [Fact]
    public void ApoReaderDistinguishesModeEqualizerDownmixAndGameGains()
    {
        string[] lines = ["sysfx_disable: false", "virtualizer:", "  - enable: true",
            "  - cef_name_hki: downmix.hki", "mode_equalizer:", "  coeffs:", "    - enables: [1]",
            "  params:", "    - enables: [0]", "    - gain: [10]", "equalizer:", "  enable: false",
            "  params:", "    - fc: [31.5,63,125,250,500,1000,2000,4000,8000,16000,0,0]",
            "    - gain: [1,2,0,0,0,0,0,0,0,0,0,0]", "drc:", "  - enable: true"];
        var config = Audio.InzoneApoConfig.Parse(lines);
        Assert.Equal(10, config.Gains.Length);
        Assert.Equal(1, config.Gains[0]);
        Assert.False(config.Equalizer);
        Assert.True(config.Compression);
        Assert.Equal("downmix.hki", config.Hki);
        Assert.Throws<InvalidDataException>(() => Audio.InzoneApoConfig.Parse(lines.Take(10)));
    }

    [Fact]
    public void ProfilesRoundTripWithoutADeviceWrite()
    {
        using var json = new MemoryStream();
        var presets = Enum.GetValues<Audio.InzonePreset>().Select(p =>
            Audio.InzoneProfile.Create(p.ToString(), p, Audio.InzoneDrc.Low, true, Enumerable.Range(-5, 10))).ToArray();
        Audio.InzoneProfile.Export(json, presets);
        json.Position = 0;
        var loaded = Audio.InzoneProfile.Import(json);
        Assert.Equal(presets.Length, loaded.Length);
        foreach (var p in presets)
        {
            var item = Assert.Single(loaded, v => v.Preset == p.Preset);
            Assert.Equal(p.Gains.ToArray(), item.Gains.ToArray());
            Assert.Equal(Audio.InzoneDrc.Low, item.Compression);
            Assert.True(item.Surround);
        }
        Assert.Throws<InvalidDataException>(() => Audio.InzoneProfile.Create("bad", Audio.InzonePreset.Custom,
            custom: Enumerable.Repeat(13, 10)));
    }

    [Fact]
    public void ForegroundUsesRealBaselineAndRestoresOnlySelectedFields()
    {
        var before = new Audio.InzoneGameSettings(0, null, AncMode.Off, 50);
        List<Audio.InzoneGameSettings> writes = [];
        var session = new Audio.InzoneGameSession(() => before, state => { writes.Add(state); return Outcome.Applied; });
        var rule = new Audio.InzoneGameRule("Arena.exe", new(8, null, AncMode.NoiseCancel, 45));
        Assert.Equal(Outcome.Locked, session.Observe("arena",
            [rule with { Target = new(Audio: Audio.InzoneProfile.Create(" FPS", Audio.InzonePreset.Fps1)) }]));
        Assert.Empty(writes);
        Assert.Equal(Outcome.Applied, session.Observe("arena", [rule]));
        Assert.Equal(Outcome.Applied, session.Observe("arena", [rule]));
        Assert.Equal(Outcome.Applied, session.Observe(null, [rule]));
        Assert.Equal([rule.Target, before], writes);
    }

    [Fact]
    public void SizePreviewRequiresDoubleReadAndRollsBackOnTimeoutOrWrongResolution()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        int mode = 0;
        bool wrongResolution = false;
        List<int> writes = [];
        using var preview = new M10sSizePreview(() => mode, next => writes.Add(mode = next), clock,
            m => { if (m == 1 && wrongResolution) throw new IOException(); });
        preview.PreviewCentered(true);
        Assert.Equal(1, mode);
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(0, mode);
        Assert.False(preview.Confirm());
        wrongResolution = true;
        Assert.Throws<IOException>(() => preview.PreviewCentered(true));
        Assert.Null(preview.RollbackError);
        Assert.Equal([1, 0, 1, 0], writes);
        int reads = 0;
        using var unstable = new M10sSizePreview(() => reads++, _ => throw new InvalidOperationException(), clock);
        Assert.Throws<IOException>(() => unstable.PreviewCentered(true));
    }

    [Fact]
    public void FailedRestoreRetainsBaselineWithoutAutomaticReplay()
    {
        var baseline = new Audio.InzoneGameSettings(0, GameChat: 50);
        var writes = new List<Audio.InzoneGameSettings>();
        var session = new Audio.InzoneGameSession(() => baseline, next =>
        {
            writes.Add(next);
            return writes.Count == 2 ? Outcome.ReadbackMismatch : Outcome.Applied;
        });
        var rule = new Audio.InzoneGameRule("arena.game.exe", new(1, GameChat: 40));
        Assert.Equal(Outcome.Applied, session.Observe("arena.game", [rule]));
        Assert.Equal(Outcome.ReadbackMismatch, session.Observe(null, []));
        Assert.Equal(Outcome.Locked, session.Observe("arena.game", [rule]));
        Assert.Equal(Outcome.Applied, session.Restore());
        Assert.Equal([rule.Target, baseline, baseline], writes);
    }

    [Fact]
    public void PresetRefreshMustStillMatchTheVerifiedMode()
    {
        var ddc = new M10sDdc(() => [Panel], _ => [Parameter(0xE0, 0, 7)], (_, c, v) => Parameter(c, v, 7));
        var result = ddc.Apply(Panel.Id, new(0xE0, 1));
        Assert.Equal(Outcome.ReadbackMismatch, result.Result);
        Assert.Contains("实际 0", Assert.Single(result.Actual.Diagnostics));
        Assert.Equal(Access.Read, result.Actual.Items[0xE0].Access);
    }
}
