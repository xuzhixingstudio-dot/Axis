using Windows.Storage;
using Windows.Storage.Pickers;

namespace UniHub.UI;

public sealed partial class MainWindow
{
    string ruleProcess = "";
    PicturePreset? rulePicture;
    AncMode? ruleAnc;
    int? ruleMix;
    EqProfile? ruleProfile;

    void ClearAudioDrafts()
    {
        ruleProcess = "";
        rulePicture = null;
        ruleAnc = null;
        ruleMix = null;
        ruleProfile = null;
    }

    Element EqSection(Device d)
    {
        if (With<GameAudio>() is not { } session || session.Find<GameAudio>() is not { } audio)
            return Box(V(12, Heading(Loc.GraphicEQ.Text, "AUDIO"), Note(Loc.ConnectTheReceiverToSeeAudioProfiles.Text, true)));
        var why = Blocked(session, audio.Id);
        bool can = why == null;
        var selected = audio.Selected;
        void Save(EqProfile p) { if (!CapabilityEquality.Profile(p, selected)) Put(session, new SetEqProfile(p)); }
        void Bands(ImmutableArray<int> gains) => Save(selected with { Preset = EqPreset.Custom, Name = selected.Preset == EqPreset.Custom ? selected.Name : Loc.Custom.Zh, Gains = gains });

        var graph = Top(V(16, Pair(Heading(Loc.Value10BandEQ.Text), M(ConsoleLabels.Eq(selected.Preset) + (selected.Preset == EqPreset.Custom && selected.Name != Loc.Custom.Zh ? "  ·  " + selected.Name : ""), Slate)),
            Box(Wrap(Loc.LocalEqOnly.Text, FBody, Amber), P.WarningPanel, 12, 10, Clear),
            EqGraph(audio.Frequencies, selected.Gains, can, Bands),
            Cells(10, 6, selected.Gains.Select((gain, i) => (Element)V(4,
                Nudge("\uE710", () => Bands(selected.Gains.SetItem(i, gain + 1)), can && gain < 12, Loc.RaiseBand.Format(i + 1)),
                Nudge("\uE738", () => Bands(selected.Gains.SetItem(i, gain - 1)), can && gain > -12, Loc.LowerBand.Format(i + 1)))))));

        var presets = new[] { EqPreset.Fps1, EqPreset.Fps2, EqPreset.BassBoost, EqPreset.Flat, EqPreset.Custom };
        var side = Top(V(16, Pair(Heading(Loc.FactoryPresets.Text), why == null ? StatusLine(Loc.LocalProfile.Text, Mint) : StatusLine(why, Amber)),
            OptionCells(3, presets.Where(p => p == EqPreset.Custom || audio.Presets.Any(x => x.Preset == p)).Select(p => (ConsoleLabels.Eq(p), p == selected.Preset, (Action)(() =>
                Save(p == EqPreset.Custom ? selected with { Preset = p, Name = Loc.Custom.Zh } :
                    audio.Presets.First(x => x.Preset == p) with { Compression = selected.Compression, Surround = selected.Surround })))), can),
            Rule(),
            Titled(Loc.Compression.Text, Segmented(Enum.GetValues<CompressionLevel>().Select(c => (ConsoleLabels.Compression(c), c == selected.Compression, (Action)(() => Save(selected with { Compression = c })))), enabled: can)),
            SwitchRow(Loc.Surround.Text, Loc.SavedAndExportedWithTheProfile.Text, selected.Surround, on => Save(selected with { Surround = on }), can),
            Rule(),
            Even(8, Btn(Loc.ImportProfile.Text, () => ImportEq(session), enabled: can), Btn(Loc.ExportProfile.Text, () => ExportEq(session), P.Accent, P.OnAccent, 34, enabled: can)),
            M(Loc.ImportOneJSONProfileUpTo64.Text, P.Muted)));

        static string State(bool? on) => on switch { true => Loc.Loaded.Text, false => Loc.NotLoaded.Text, _ => Loc.NotRead.Text };
        var apo = Top(V(14, Heading(Loc.AudioProcessing.Text),
            Pair(T(Loc.StreamAPO.Text, FBody), StatusLine(State(audio.StreamApo), audio.StreamApo == true ? Mint : P.Muted)),
            Pair(T(Loc.EndpointAPO.Text, FBody), StatusLine(State(audio.EndpointApo), audio.EndpointApo == true ? Mint : P.Muted)),
            Pair(T(Loc.WindowsSpatialSound.Text, FBody), M(audio.SpatialFormat ?? Loc.NotRead.Text, Slate, FSmall)),
            Note(Loc.EditSaveAndSwitchProfilesHereUniHub.Text)));
        return Columns(18, (13, TopBox(graph)), (8, Top(V(18, Box(side), Box(apo)))));
    }

    static Element EqGraph(ImmutableArray<decimal> frequencies, ImmutableArray<int> gains, bool enabled, Action<ImmutableArray<int>> commit)
    {
        const double height = 310, left = 40, right = 6;
        var work = gains;
        var values = gains.Select(_ => Num("", FCaption, Slate)).ToArray();
        // Ten equal lanes. A node sits in the middle of its own, so the axis starts half a lane before the first one.
        var plate = new CurvePlate(new(left, 28, right, 28, -.5, gains.Length - .5, -12, 12), height)
        {
            Nodes = () => [.. work.Select((gain, i) => new Point(i, gain))],
            Columns = [.. gains.Select((_, i) => ((double)i, i < frequencies.Length ? ConsoleLabels.Frequency(frequencies[i]) : $"{i + 1}"))],
            Rows = [.. new[] { -12, -6, 0, 6, 12 }.Select(db => ((double)db, db == 0 ? "0 dB" : $"{db:+0;-0}"))],
            Lanes = true, Ground = 0, Datum = 0, Stroke = () => P.Graph,
            Read = (_, at) => $"{at.Y:+0;-0;0}",
            Move = enabled ? (i, to) => work = work.SetItem(i, (int)Math.Clamp(Math.Round(to.Y), -12, 12)) : null,
            Commit = () => { if (!work.AsSpan().SequenceEqual(gains.AsSpan())) commit(work); },
            Cancel = () => work = gains,
            Spoken = () => Loc.Value10BandEQCurve.Text + string.Join("，", work.Select((gain, i) => $"{(i < frequencies.Length ? ConsoleLabels.Frequency(frequencies[i]) : $"{i + 1}")} {gain:+0;-0;0} dB"))
        };
        foreach (var value in values) { value.TextAlignment = TextAlignment.Center; Drop(plate.Above, value, 0, 2); }
        plate.Drawn += () =>
        {
            double lane = (plate.ActualWidth - left - right) / values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                values[i].Text = $"{work[i]:+0;-0;0}";
                values[i].Width = lane;
                Canvas.SetLeft(values[i], left + lane * i);
            }
        };
        if (!enabled) plate.Opacity = ControlDisplay.Opacity(false);
        return Sunk(plate, new(8, 10, 10, 6));
    }

    // File pickers stay outside the queue. Only the hub call takes its turn.
    void ExportEq(Device session) => Post(session.Id, "eq-export", async () =>
    {
        var reply = await hub.ExecuteAsync(new Write(session.Id, new ExportEqProfile()));
        if (closed) return;
        state = reply.State;
        var json = Cap<GameAudio>(session.Id)?.ExportJson;
        if (!reply.Success || json == null) { Notify(reply.Message ?? Loc.CouldNotCreateProfileRetry.Text, fault: true); return; }
        SaveEq(json);
    });
    async void SaveEq(string json)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = $"{Loc.ProductName.Text}-EQ" };
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
            if (await picker.PickSaveFileAsync() is not { } file) return;
            await FileIO.WriteTextAsync(file, json);
            Notify(Loc.AudioProfileExported.Text + file.Name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { Notify(Loc.ExportFailedCheckFolderPermissions.Text, fault: true); }
    }

    async void ImportEq(Device session)
    {
        try
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add(".json");
            if (await picker.PickSingleFileAsync() is not { } file) return;
            if ((await file.GetBasicPropertiesAsync()).Size > 65536) { Notify(Loc.ProfileExceeds64KBImportCanceled.Text); return; }
            var json = await FileIO.ReadTextAsync(file);
            if (!closed) Put(session, new ImportEqProfile(json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or ArgumentException) { Notify(Loc.CannotReadSelectedFile.Text, fault: true); }
    }

    // A rule applies when the named process comes to the front and is undone when it leaves.
    Element RuleSection(Device d)
    {
        if (With<GameAudio>() is not { } session || session.Find<GameAudio>() is not { } audio)
            return Box(V(12, Heading(Loc.GameSwitching.Text), Note(Loc.ConnectTheReceiverToEditRules.Text, true)));
        var why = Blocked(session, audio.Id);
        bool can = why == null;
        var process = new TextBox { PlaceholderText = Loc.GameProcessEGCs2Exe.Text, Text = ruleProcess, MaxLength = 255, CornerRadius = new(10), IsEnabled = can, RequestedTheme = WindowTheme.Requested };
        NameOf(process, Loc.GameProcessName.Text);
        var save = Btn(Loc.AddOrUpdate.Text, Add, P.Accent, P.OnAccent, enabled: false);
        void ValidateRule() => save.IsEnabled = can && !string.IsNullOrWhiteSpace(ruleProcess) &&
            (rulePicture, ruleAnc, ruleMix, ruleProfile) is not (null, null, null, null);
        ValidateRule();
        process.TextChanged += (_, _) => { ruleProcess = process.Text; ValidateRule(); };
        (PicturePreset?, string)[] pictures = [(null, Loc.NoChange.Text), .. ConsoleLabels.Presets.Select(p => ((PicturePreset?)p, ConsoleLabels.Preset(p)))];
        (AncMode?, string)[] noise = [(null, Loc.NoChange.Text), (AncMode.NoiseCancel, Loc.ANC.Text), (AncMode.Ambient, Loc.Ambient.Text), (AncMode.Off, Loc.Off.Text)];
        (EqProfile?, string)[] profiles = [(null, Loc.NoChange.Text), .. audio.Presets.Select(p => ((EqProfile?)p, ConsoleLabels.Eq(p.Preset))), (audio.Selected, Loc.CurrentProfile.Text + ConsoleLabels.Eq(audio.Selected.Preset))];
        var mixer = V(8, SwitchRow(Loc.SetGameChatBalance.Text, null, ruleMix != null, on => { ruleMix = on ? 50 : null; Render(); }, can));
        if (ruleMix is int mix) mixer.Children.Add(Level(Loc.Balanced.Text, mix, 0, 100, can, n => { ruleMix = n; Render(); }, n => $"{100 - n} / {n}", nameWidth: 72, step: d.Find<AudioBalance>()?.Step ?? 1));
        void Add()
        {
            var name = ruleProcess.Trim();
            if (name == "") Notify(Loc.EnterTheGameProcessName.Text);
            else if ((rulePicture, ruleAnc, ruleMix, ruleProfile) is (null, null, null, null)) Notify(Loc.SelectAtLeastOneSetting.Text);
            else
            {
                var rule = new GameProfile(name, rulePicture, ruleAnc, ruleMix, ruleProfile);
                ClearAudioDrafts();
                Put(session, new SaveGameProfile(rule));
            }
        }
        var editor = Top(V(16, Pair(Heading(Loc.NewRule.Text), why == null ? StatusLine(Loc.Editable.Text, Mint) : StatusLine(why, Amber)),
            Titled(Loc.GameProcess.Text, process), Titled(Loc.PicturePreset.Text, Picker(pictures, p => p == rulePicture, p => { rulePicture = p; ValidateRule(); }, can, Loc.PicturePreset.Text)),
            Titled(Loc.ANC.Text, Picker(noise, a => a == ruleAnc, a => { ruleAnc = a; ValidateRule(); }, can, Loc.ANCMode.Text)),
            Titled(Loc.EQProfile.Text, Picker(profiles, p => CapabilityEquality.Profile(p, ruleProfile), p => { ruleProfile = p; ValidateRule(); }, can, Loc.EQProfile.Text)), mixer,
            save,
            M(Loc.AMatchingProcessReplacesItsRuleOn.Text, P.Muted)));

        var list = Top(V(12, Pair(Heading(Loc.GameSwitching.Text), StatusLine(Loc.Rules.Format(audio.Rules.Length), audio.Rules.Length > 0 ? Mint : P.Muted))));
        if (audio.Rules.IsEmpty) list.Children.Add(Wrap(Loc.NoRulesYetChoosePictureANCAnd.Text, FBody, Slate));
        foreach (var rule in audio.Rules)
        {
            string[] parts = [.. new[] { rule.Picture is { } p ? Loc.EqWorkbenchPicture.Text + ConsoleLabels.Preset(p) : null, rule.Anc is { } a ? AncName(a) : null,
                rule.GameChat is int g ? Loc.Balance.Format(100 - g, g) : null, rule.Profile is { } e ? Loc.EQ.Text + ConsoleLabels.Eq(e.Preset) : null }.OfType<string>()];
            list.Children.Add(Inner(Columns(12, (1, V(3, T(rule.ProcessName, FBody, Ink, true), T(string.Join("  ·  ", parts), FCaption, Slate))),
                (0, Btn(Loc.Edit.Text, () => { (ruleProcess, rulePicture, ruleAnc, ruleMix, ruleProfile) = (rule.ProcessName, rule.Picture, rule.Anc, rule.GameChat, rule.Profile); Render(); }, CardFill, height: 28, enabled: can)),
                (0, Btn(Loc.Delete.Text, () => Put(session, new SaveGameProfile(rule, true)), CardFill, Slate, 28, enabled: can))), 14, 14));
        }
        return Columns(18, (11, TopBox(list)), (10, TopBox(editor)));
    }
}
