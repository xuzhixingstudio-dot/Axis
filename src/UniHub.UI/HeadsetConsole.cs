namespace UniHub.UI;

// Headset bench: noise control and mixer first, then per-game profiles and the offline equalizer.
public sealed partial class MainWindow
{
    static bool Belongs(Endpoint port, Device headset) => port.LinkedDevice == headset.Id ||
        port.LinkedDevice == null && port.Label.Contains(ShortName(headset), StringComparison.OrdinalIgnoreCase);
    static string PortName(Endpoint port) => port.Capture ? Loc.Microphone.Text : port.Label.Split(" - ").Last().TrimEnd(')').Split(' ').Last();

    string[] PortIds(Device d) => With<AudioRouting>()?.Find<AudioRouting>()!.Endpoints.Values.Where(e => Belongs(e, d)).OrderBy(e => e.Capture).ThenBy(e => e.Label).Select(e => e.Id).ToArray() ?? [];
    Endpoint? Port(string session, string port) => Cap<AudioRouting>(session)?.Endpoints.GetValueOrDefault(port);

    // Left: what the ears hear right now, noise control first. Right: the settings that are adjusted once in a while.
    Element AcousticBench(Device d)
    {
        var id = d.Id;
        var core = Card(id, () =>
        {
            var now = Now(d) ?? d;
            var ambient = now.Find<AmbientSound>();
            bool listening = ambient != null && Blocked(now, ambient.Id) == null;
            var body = V(12, Pair(Heading(Loc.ANCAmbient.Text, "AUDIO"), now.Find<Anc>() == null ? StatusLine(Loc.Pending.Text, P.Muted) : StatusOf(now, CapabilityId.Anc)),
                CardCore(Loc.CurrentMode.Text, ink => CoreValue(() => Cap<Anc>(id) is { } a ? AncName(a.Mode) : Loc.Pending.Text, 34, false, ink), Reading(() => Cap<Battery>(id) is { } b ? Loc.DesktopBatteryLabel.Format(b.Percent) + (b.Charging ? Loc.DesktopCharging.Text : "") : Loc.BatteryPending.Text, FSmall, P.Dark ? P.HeroSecondary : Slate, false)),
                NoiseStrip(now),
                Level(id, Loc.AmbientLevel.Text, () => Cap<AmbientSound>(id)?.Level, 1, 20, listening, n => { if (Cap<AmbientSound>(id) is { } a) Put(d, new SetAmbientSound(n, a.VoiceFocus)); }, n => $"{n} / 20", nameWidth: 84),
                FlipRow(id, Loc.VoiceFocus.Text, Loc.EmphasizeVoicesAndReduceLowFrequencyBackground.Text, () => Cap<AmbientSound>(id)?.VoiceFocus == true, on => { if (Cap<AmbientSound>(id) is { } a) Put(d, new SetAmbientSound(a.Level, on)); }, listening));
            body.Children.Add(ambient == null ? Note(UiPolicy.Pending(now) ?? Loc.ConnectTheHeadsetAndReadItsSettings.Text)
                : Reading(() => listening && Cap<Anc>(id)?.Mode != AncMode.Ambient ? Loc.SettingsAreSavedSwitchToAmbientMode.Text : "", FCaption, Slate, false));
            return Box(Columns(26, (0, Art(now, 190, 240, HeadsetArt, false)), (1, body)), pad: 16);
        });
        var mixer = Area(() => string.Join("|", PortIds(d)) + (With<AudioRouting>() is { } s ? Shape(s.Id) : ""), () =>
        {
            var ports = PortIds(d);
            var body = V(14, Pair(Heading(Loc.Mixer.Text, "AUDIO"), StatusLine(ports.Length > 0 ? Loc.Channels.Format(ports.Length) : Loc.WaitingForReceiver.Text, ports.Length > 0 ? Mint : P.Muted)));
            if (With<AudioRouting>() is { } session && ports.Length > 0) body.Children.Add(Even(12, ports.Select(p => PortFader(session, p)).ToArray()));
            else body.Children.Add(Wrap(Loc.ConnectTheReceiverToDisplayItsMixer.Text, FBody, Slate));
            return Box(body, pad: 16);
        });
        return Bench(V(14, core, mixer), Inspector(Card(id, () => VoicePanel(Now(d) ?? d)), MicrophonePanel(), Card(id, () => PowerOffPanel(Now(d) ?? d))));
    }

    Element VoicePanel(Device d)
    {
        var id = d.Id;
        bool Can(Capability? c) => c != null && Blocked(d, c.Id) == null;
        var (tone, balance) = (d.Find<Sidetone>(), d.Find<AudioBalance>());
        var group = Group(Loc.AudioConsole.Text, null,
            Level(id, Loc.MicSidetone.Text, () => Cap<Sidetone>(id)?.Level, 0, 10, Can(tone), n => Put(d, new SetSidetone(n)), n => n == 0 ? Loc.Off.Text : $"{n} / 10", nameWidth: 76),
            V(4, T(Loc.GameChatBalance.Text, FBody, Ink), Level(id, "", () => Cap<AudioBalance>(id)?.GameChat, 0, 100, Can(balance), n => Put(d, new SetBalance(n)), n => $"{100 - n} / {n}", step: Math.Max(1, balance?.Step ?? 1), center: 50, spoken: Loc.GameAndChatBalance.Text),
                Pair(T(Loc.MoreGame.Text, FCaption, Slate), T(Loc.MoreChat.Text, FCaption, Slate))));
        if (tone == null || balance == null) group.Children.Add(Note(Loc.ItemsWithoutReadbackRemainLocked.Text));
        return group;
    }

    Element PowerOffPanel(Device d)
    {
        var id = d.Id;
        var timer = d.Find<AutoPowerOff>();
        return Group(Loc.AutoPowerOff.Text, timer == null ? T(Loc.Pending.Text, FCaption, Slate) : null, Strip(id, new[] { 0, 5, 15, 30, 60, 180 }.Select(n => (n, n == 0 ? Loc.Never.Text : $"{n}")).ToArray(),
            () => Cap<AutoPowerOff>(id)?.Minutes, n => Put(d, new SetAutoPowerOff(n)), timer != null && Blocked(d, timer.Id) == null), T(Loc.Minutes.Text, FCaption, Slate));
    }

    Element PortFader(Device session, string port)
    {
        var first = Port(session.Id, port)!;
        bool can = EndpointWritable(session, first);
        var value = Num("", 20);
        var name = T(PortName(first), FBody, Ink, true);
        value.HorizontalAlignment = name.HorizontalAlignment = HorizontalAlignment.Center;
        ToolTipService.SetToolTip(name, first.Label);
        var fader = Fader(first.Volume, 0, 100, v => Put(session, new PatchEndpoint(port, Volume: (int)v)), v => value.Text = v + "%", first.SoftLimit, can, 120);
        NameOf(fader, PortName(first) + Loc.Volume.Text);
        binder.Bind(() => Port(session.Id, port)?.Volume, v => { if (v is int n) { fader.Show(n); value.Text = n + "%"; } }, lane: session.Id, held: () => fader.Held);
        var mute = Area(() => Port(session.Id, port)?.Muted == true, () =>
        {
            bool muted = Port(session.Id, port)?.Muted == true;
            var key = Btn(H(6, Icon(muted ? "\uE74F" : "\uE767", 13, muted ? Amber : Slate), T(muted ? Loc.Muted.Text : Loc.Mute.Text, FCaption, muted ? Amber : Slate, true)),
                () => Put(session, new PatchEndpoint(port, Muted: !muted)), CardFill, height: 28, enabled: can, pad: 10);
            key.HorizontalAlignment = HorizontalAlignment.Center;
            return key;
        }, lane: session.Id);
        return Inner(V(10, name, value, fader, mute), 12, 16);
    }

    // Real capture endpoint volume through the session, not a vendor side channel.
    Element MicrophonePanel() => Area(() => With<GameAudio>() is { } s ? Shape(s.Id) + Cap<GameAudio>(s.Id)?.MicrophoneId : "", () =>
    {
        if (With<GameAudio>() is not { } session || session.Find<GameAudio>() is not { MicrophoneId: { } mic } audio) return Group(Loc.LiveMicrophone.Text, null, Note(Loc.HeadsetMicrophoneNotFound.Text, true));
        var id = session.Id;
        bool can = Blocked(session, audio.Id) == null;
        return Group(Loc.LiveMicrophone.Text, null, Level(id, Loc.InputGain.Text, () => Cap<GameAudio>(id)?.Gain, 0, 100, can, n => Put(session, new SetMicrophone(mic, n, null)), n => $"{n}%", nameWidth: 76),
            FlipRow(id, Loc.MuteMic.Text, Loc.ChangesTheWindowsRecordingEndpointForAll.Text, () => Cap<GameAudio>(id)?.Muted == true, on => Put(session, new SetMicrophone(mic, null, on)), can && audio.Muted != null));
    });
}
