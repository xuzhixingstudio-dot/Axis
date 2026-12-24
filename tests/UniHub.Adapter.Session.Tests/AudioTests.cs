using System.Runtime.InteropServices;
using System.Text.Json;
using UniHub.Adapter.WindowsAudio;

namespace UniHub.Adapter.Session.Tests;

public sealed class AudioTests
{
    private sealed class FakeAudio : IAudioSession
    {
        public AudioPort Port = new("speaker", "Genelec 9320", Flow.Playback, 90, false, false, false, false);
        public bool Online = true;
        public bool IgnoreVolume;
        public List<string> Writes { get; } = [];
        public IReadOnlyList<AudioPort> Enumerate() => Online ? [Port] : [];
        public void SetVolume(string id, int percent)
        {
            Assert.Equal(Port.Id, id);
            Writes.Add($"volume={percent}");
            if (!IgnoreVolume) Port = Port with { Volume = percent };
        }

        public void SetMute(string id, bool muted)
        {
            Assert.Equal(Port.Id, id);
            Writes.Add($"mute={muted}");
            Port = Port with { Muted = muted };
        }
    }

    private readonly FakeAudio audio = new();
    private readonly Driver driver;

    public AudioTests()
    {
        driver = new(audio, new(new(10, 0, 26300), () => 0, (id, role) =>
        {
            audio.Writes.Add($"{role}={id}");
            audio.Port = role switch
            {
                Role.Multimedia => audio.Port with { Multimedia = true },
                Role.Communications => audio.Port with { Communications = true },
                _ => audio.Port with { Console = true }
            };
            return 0;
        }));
    }

    [Fact]
    public void ExternalLoudPullIsReadOnlyAndLoweringOrMutingDoesNotRequireConsent()
    {
        var endpoint = driver.Read().Endpoints["speaker"];
        Assert.Equal(90, endpoint.Volume);
        Assert.False(endpoint.PrivateHidWritable);
        Assert.Equal(80, endpoint.SoftLimit);
        Assert.Empty(audio.Writes);
        Assert.Equal(Outcome.Applied, driver.Apply(new("speaker", 85)));
        Assert.Equal(Outcome.Applied, driver.Apply(new("speaker", Muted: true)));
        Assert.Equal(Outcome.ConfirmationRequired, driver.Apply(new("speaker", Muted: false)));
        Assert.Equal(Outcome.Applied, driver.Apply(new("speaker", 80, false)));
        Assert.Equal(Outcome.ConfirmationRequired, driver.Apply(new("speaker", 81)));
        Assert.Equal(Outcome.Applied, driver.Apply(new("speaker", 81, ConfirmLoud: true)));
        Assert.Equal(["volume=85", "mute=True", "volume=80", "mute=False", "volume=81"], audio.Writes);
    }

    [Fact]
    public void MarkingAnArbitraryPlaybackEndpointProtectsAllWritesById()
    {
        audio.Port = audio.Port with { Label = "USB DAC", Volume = 75 };
        var marked = new Driver(audio, driver.Policy) { MonitorEndpoints = ["speaker"] };
        Assert.Null(driver.Read().Endpoints["speaker"].SoftLimit);
        Assert.Equal(80, marked.ReadSession().Endpoints["speaker"].SoftLimit);
        Assert.Equal(Outcome.ConfirmationRequired, marked.ApplySession(new("speaker", 81)));
        Assert.Empty(audio.Writes);
        audio.Port = audio.Port with { Label = "Neumann MT 48" };
        Assert.Equal(80, driver.Read().Endpoints["speaker"].SoftLimit);
    }

    [Fact]
    public void MutingPrecedesGainAndIndependentRolesUseTheGate()
    {
        driver.Policy.Enabled = true;
        Assert.Equal(Outcome.ConfirmationRequired, driver.Apply(new("speaker", MakeDefault: true)));
        Assert.Equal(Outcome.Applied, driver.Apply(new("speaker", 95, true, true, true), Role.Communications));
        Assert.Equal(["mute=True", "volume=95", "Communications=speaker"], audio.Writes);
    }

    [Fact]
    public void DisabledGateRejectsWholeCombinedPatchWithoutDisablingVolume()
    {
        Assert.False(driver.Read().PolicyConfigEnabled);
        driver.Policy.Enabled = true;
        Assert.True(driver.Read().PolicyConfigEnabled);
        driver.Policy.Enabled = false;
        Assert.Equal(Outcome.PolicyDisabled, driver.Apply(new("speaker", 39, MakeDefault: true)));
        Assert.Empty(audio.Writes);
        Assert.Equal(Outcome.Applied, driver.Apply(new("speaker", 39)));
        Assert.Equal(["volume=39"], audio.Writes);
    }

    [Theory]
    [InlineData(10, 0, 21999)]
    [InlineData(10, 0, 27000)]
    [InlineData(10, 1, 26300)]
    [InlineData(11, 0, 26300)]
    public void UnknownBuildStaysDisabledWithoutProbing(int major, int minor, int build)
    {
        var gate = new PolicyConfigGate(new(major, minor, build), () => throw new InvalidOperationException(),
            (_, _) => throw new InvalidOperationException()) { Enabled = true };
        Assert.False(gate.Enabled);
        Assert.Null(gate.ProbeHResult);
        Assert.Equal(Outcome.PolicyDisabled, new Driver(audio, gate).Apply(new("speaker", MakeDefault: true)));
    }

    [Theory]
    [InlineData(22000)]
    [InlineData(22621)]
    [InlineData(26300)]
    [InlineData(26999)]
    public void SupportedBuildRequiresSuccessfulQueryInterfaceAndCanReprobe(int build)
    {
        int queries = 0;
        const int noInterface = unchecked((int)0x80004002);
        var gate = new PolicyConfigGate(new(10, 0, build), () => ++queries == 1 ? noInterface : 0,
            (_, _) => throw new InvalidOperationException());
        Assert.False(gate.Enabled);
        Assert.Equal(0, queries);
        gate.Enabled = true;
        Assert.False(gate.Enabled);
        Assert.Equal(noInterface, gate.ProbeHResult);
        Assert.Equal(Outcome.PolicyDisabled, new Driver(audio, gate).ApplySession(new("speaker", 40, MakeDefault: true)));
        Assert.Empty(audio.Writes);
        gate.Enabled = true;
        Assert.True(gate.Enabled);
        Assert.Equal(2, queries);
    }

    [Fact]
    public void ActivationFailureLeavesVolumeAvailable()
    {
        var gate = new PolicyConfigGate(new(10, 0, 26300), () => throw new COMException(), (_, _) => 0)
            { Enabled = true };
        Assert.False(gate.Enabled);
        Assert.True(gate.ProbeHResult < 0);
        Assert.Equal(Outcome.Applied, new Driver(audio, gate).ApplySession(new("speaker", 40)));
    }

    [Fact]
    public void SessionVerifiesEachRoleAndDoesNotRewriteCurrentDefault()
    {
        driver.Policy.Enabled = true;
        Assert.True(driver.ReadSession().PolicyConfigEnabled);
        var patch = new PatchEndpoint("speaker", MakeDefault: true);
        Assert.Equal(Outcome.ConfirmationRequired, driver.ApplySession(patch, Role.Communications));
        audio.Port = audio.Port with { Volume = 80 };
        Assert.Equal(Outcome.Applied, driver.ApplySession(patch, Role.Communications));
        Assert.Equal("speaker", driver.ReadSession(Role.Communications).DefaultEndpoint);
        Assert.Empty(driver.ReadSession().DefaultEndpoint);
        Assert.Equal(Outcome.Applied, driver.ApplySession(patch));
        Assert.Equal("speaker", driver.ReadSession().DefaultEndpoint);
        Assert.Equal(Outcome.Applied, driver.ApplySession(patch));
        Assert.Equal(["Communications=speaker", "Multimedia=speaker"], audio.Writes);
        Assert.Equal(0, driver.Policy.SwitchHResult);
        audio.Port = audio.Port with { Flow = Flow.Capture };
        Assert.Equal(Outcome.NotFound, driver.ApplySession(patch));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SuccessHResultCannotReplaceAnIndependentRoleRead(bool online)
    {
        var gate = new PolicyConfigGate(new(10, 0, 26300), () => 0, (_, _) =>
        {
            audio.Online = online;
            audio.Port = audio.Port with { Communications = true };
            return 0;
        }) { Enabled = true };
        Assert.Equal(Outcome.ReadbackMismatch, new Driver(audio, gate).ApplySession(
            new("speaker", MakeDefault: true, ConfirmLoud: true)));
        Assert.True(gate.Enabled);
    }

    [Fact]
    public void IgnoredVolumeReductionPreventsUnmuteAndSwitch()
    {
        audio.Port = audio.Port with { Muted = true };
        audio.IgnoreVolume = true;
        driver.Policy.Enabled = true;
        Assert.Equal(Outcome.ReadbackMismatch, driver.ApplySession(new("speaker", 40, false, true)));
        Assert.Equal(["volume=40"], audio.Writes);
    }

    [Fact]
    public void FailedComSwitchDisablesPolicy()
    {
        var gate = new PolicyConfigGate(new(10, 0, 26100), () => 0, (_, _) => throw new COMException()) { Enabled = true };
        Assert.Equal(Outcome.PolicyDisabled, new Driver(audio, gate).Apply(
            new("speaker", MakeDefault: true, ConfirmLoud: true)));
        Assert.False(gate.Enabled);
    }

    [Fact]
    public void FailedSwitchReportsAlreadyAppliedVolumeChange()
    {
        const int denied = unchecked((int)0x80070005);
        var gate = new PolicyConfigGate(new(10, 0, 26100), () => 0, (_, _) => denied) { Enabled = true };
        Assert.Equal(Outcome.Partial, new Driver(audio, gate).Apply(new("speaker", 35, MakeDefault: true)));
        Assert.Equal(["volume=35"], audio.Writes);
        Assert.Equal(denied, gate.SwitchHResult);
        Assert.False(gate.Enabled);
    }

    [Fact]
    public void InvalidUnknownAndCaptureWritesNeverReachTheSession()
    {
        Assert.Equal(Outcome.Invalid, driver.Apply(new("speaker")));
        Assert.Equal(Outcome.Invalid, driver.Apply(new("speaker", -1)));
        Assert.Equal(Outcome.Invalid, driver.Apply(new("speaker", 101)));
        Assert.Equal(Outcome.NotFound, driver.Apply(new("missing", 0)));
        audio.Port = audio.Port with { Flow = Flow.Capture };
        Assert.Equal(Outcome.NotFound, driver.Apply(new("speaker", 0)));
        Assert.Empty(audio.Writes);
    }

    [Fact]
    public void FixtureMapsOnlyPlaybackPortsAndPreservesSeparateCommunicationDefault()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "audio-endpoints.json"));
        Assert.DoesNotMatch(@"[a-fA-F0-9]{8}-[a-fA-F0-9]{4}-", json);
        var ports = JsonSerializer.Deserialize<AudioPort[]>(json)!;
        var routing = Codec.Routing(ports, false);
        Assert.Equal(7, routing.Endpoints.Count);
        Assert.Equal(4, ports.Count(p => p.Flow == Flow.Capture));
        Assert.Equal(EndpointKind.ProfessionalInterface, ports.Single(p => p.Id == routing.DefaultEndpoint).Kind);
        Assert.Equal(EndpointKind.Hdmi, ports.Single(p => p.Flow == Flow.Playback && p.Communications).Kind);
        Assert.Contains(ports, p => p.Kind == EndpointKind.GamingHeadset);
        Assert.Equal(4, routing.Endpoints.Values.Count(e => e.SoftLimit == 80));
        Assert.All(routing.Endpoints.Values.Where(e => e.Label.Contains("Neumann")), e => Assert.Equal(80, e.SoftLimit));
    }
}
