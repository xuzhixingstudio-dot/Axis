namespace UniHub.Core.Tests;

public sealed class SessionTests : HubTest
{
    private Layout Current => Get<DisplayTopology>("displays").Layout;
    private Layout SwitchTo(string id) => new(id, Current.Screens
        .SetItem(Current.Primary, new(false, false)).SetItem(id, new(true, false)));
    private Endpoint Speaker => Get<AudioRouting>("audio").Endpoints["speaker"];

    [Fact]
    public void ConsecutiveLayoutAndHdrExpireToFirstConfirmedLayout()
    {
        var first = Current;
        Put("displays", new SetLayout(SwitchTo("tv")));
        Advance(12000);
        Put("displays", new SetHdr("tv", true));
        Advance(14999);
        Assert.True(Current.Screens["tv"].Hdr);
        Advance(1);
        Assert.Equal(first, Current);
        Assert.Null(State.DisplayConfirmationDeadline);
    }

    [Fact]
    public void PreviewIsDiscardedBeforeHandleOrConnectionLoss()
    {
        var original = Current;
        Put("displays", new SetHdr("desktop", true));
        Run(new SetMaintenance(true, "windows"));
        Assert.Equal(original, Current);
        Assert.Null(State.DisplayConfirmationDeadline);
        Put("displays", new SetHdr("desktop", true), Outcome.Locked);
        Run(new SetMaintenance(false, "windows"));
        Put("displays", new SetLayout(SwitchTo("tv")));
        Run(new SetReleased("displays", true));
        Assert.Equal(original, Current);
        Run(new SetReleased("displays", false));
        Put("displays", new SetLayout(SwitchTo("virtual")));
        Sim.SimulateConnection("displays", false);
        Assert.Equal(original, Current);
        Assert.Null(State.DisplayConfirmationDeadline);
    }

    [Fact]
    public void SceneSwitchRestoresPreviousDeviceValuesAndKeepsOriginalUndo()
    {
        Put("mouse", new SetPollingRate(500));
        Run(new ApplyScene("fps"));
        Run(new ApplyScene("studio"));
        Assert.Equal(500, Get<PollingRate>("mouse").Hz);
        Assert.False(State.Competitive);
        Assert.Equal(45, Speaker.Volume);
        Run(new RevertScene());
        Assert.Equal(82, Get<DisplayDdc>("monitor").Items[0x10].Value);
        Assert.Equal("interface", Get<AudioRouting>("audio").DefaultEndpoint);
    }

    [Fact]
    public void HdrAloneRequiresConfirmationAndRejectsUnsupportedScreens()
    {
        Put("displays", new SetHdr("desktop", true));
        Assert.Equal(Clock.GetUtcNow().AddSeconds(15), State.DisplayConfirmationDeadline);
        Advance(15000);
        Assert.False(Current.Screens["desktop"].Hdr);
        Put("displays", new SetLayout(SwitchTo("virtual")));
        Run(new ResolveDisplay(true));
        Put("displays", new SetHdr("virtual", true), Outcome.Invalid);
        Advance(16000);
        Assert.Equal("virtual", Current.Primary);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RejectedManualPreviewNeverReplacesSceneUndo(bool explicitCancel)
    {
        var original = Current;
        Run(new ApplyScene("oled"));
        Run(new ResolveDisplay(true));
        var movie = Current;
        Assert.Equal("tv", movie.Primary);
        Put("displays", new SetLayout(SwitchTo("virtual")));
        if (explicitCancel) Run(new ResolveDisplay(false));
        else Advance(15000);
        Assert.Equal(movie, Current);
        Assert.Equal("oled", State.ActiveScene);
        Run(new RevertScene());
        Assert.Equal(original, Current);
        Assert.NotNull(State.DisplayConfirmationDeadline);
        Run(new ResolveDisplay(true));
        Assert.Equal("interface", Get<AudioRouting>("audio").DefaultEndpoint);
    }

    [Fact]
    public async Task ExternalLoudVolumeIsRespectedAndOnlyIncreasesNeedConsent()
    {
        Sim.ObserveExternalVolume("audio", "speaker", 90);
        var pulled = await Client.PullAsync();
        Assert.Equal(90, pulled.Devices["audio"].Find<AudioRouting>()!.Endpoints["speaker"].Volume);
        Put("audio", new PatchEndpoint("speaker", 85));
        Put("audio", new PatchEndpoint("speaker", Muted: true));
        Assert.True(Speaker.Muted);
        Put("audio", new PatchEndpoint("speaker", Muted: false), Outcome.ConfirmationRequired);
        Put("audio", new PatchEndpoint("speaker", 80, false));
        Put("audio", new PatchEndpoint("speaker", 81), Outcome.ConfirmationRequired);
        Assert.Equal(80, Speaker.Volume);
        Put("audio", new PatchEndpoint("speaker", 81, ConfirmLoud: true));
        Assert.Equal(81, Speaker.Volume);
        Assert.False(Speaker.PrivateHidWritable);
    }

    [Fact]
    public void PolicySwitchBlocksRoutingIncludingScenesButAllowsEndpointPatches()
    {
        Run(new SetPolicyConfig(false));
        var speaker = Speaker;
        Put("audio", new PatchEndpoint("game", 39, MakeDefault: true), Outcome.PolicyDisabled);
        Put("audio", new PatchEndpoint("game", 35));
        Assert.Equal(speaker, Speaker);
        Assert.Equal(35, Get<AudioRouting>("audio").Endpoints["game"].Volume);
        Run(new ApplyScene("oled"), Outcome.PolicyDisabled);
        Assert.Null(State.DisplayConfirmationDeadline);
        Assert.Equal("desktop", Current.Primary);
        Run(new SetPolicyConfig(true));
        Put("audio", new PatchEndpoint("game", MakeDefault: true));
        Assert.Equal("game", Get<AudioRouting>("audio").DefaultEndpoint);
    }

    [Theory]
    [InlineData("fps")]
    [InlineData("studio")]
    [InlineData("oled")]
    [InlineData("stealth")]
    public void EverySceneChangesMultipleDevicesAndCanBeReverted(string id)
    {
        var before = State;
        Run(new ApplyScene(id));
        Assert.True(State.Devices.Count(p => p.Value != before.Devices[p.Key]) >= 2);
        Assert.Equal(id == "fps", State.Competitive);
        if (State.DisplayConfirmationDeadline != null) Run(new ResolveDisplay(true));
        Run(new RevertScene());
        if (State.DisplayConfirmationDeadline != null) Run(new ResolveDisplay(true));
        Assert.Null(State.ActiveScene);
        Assert.False(State.Competitive);
        Assert.Equal("desktop", Current.Primary);
        Assert.Equal("interface", Get<AudioRouting>("audio").DefaultEndpoint);
        Assert.Equal(48, Speaker.Volume);
        Assert.False(Speaker.Muted);
        Assert.Equal(35, Get<Rgb>("he").Brightness);
        Assert.Equal(82, Get<DisplayDdc>("monitor").Items[0x10].Value);
    }
}
