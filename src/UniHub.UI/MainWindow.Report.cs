using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace UniHub.UI;

public sealed partial class MainWindow
{
    void BuildUnmatchedStrip(StackPanel list)
    {
        if (state.Live?.Protocols is not { } overview || overview.Unmatched.IsDefaultOrEmpty) return;
        int count = overview.Unmatched.Length;
        list.Children.Add(Box(Pair(T(count == 1 ? Loc.ReportOne.Text : Loc.ReportCount.Format(count), FSmall, Ink, true),
            H(8, Btn(Loc.Ignore.Text, () => OpenReportSheet(overview.Unmatched, ignoreOnly: true), Inset, Ink, height: 28),
                Btn(Loc.ReportTitle.Text, () => OpenReportSheet(overview.Unmatched), P.Accent, P.OnAccent, height: 28))),
            CardFill, 14, 7));
    }

    async void OpenReportSheet(ImmutableArray<UnmatchedDevice> devices, bool ignoreOnly = false)
    {
        if (asking || closed || devices.IsDefaultOrEmpty) return;
        asking = true;
        int revision = 0;
        var choices = V(2);
        var model = new TextBox { PlaceholderText = Loc.ReportModel.Text, MaxLength = 80, RequestedTheme = WindowTheme.Requested };
        var preview = Wrap("", FSmall, Ink);
        preview.IsTextSelectionEnabled = true;
        var status = Wrap(Loc.ReportChoose.Text, FCaption, Slate);
        HardwareReportDraft? draft = null;
        var copy = Btn(Loc.ReportCopy.Text, Copy, P.Accent, P.OnAccent, enabled: false);
        var save = Btn(Loc.ReportSave.Text, Save, enabled: false);
        var open = Btn(Loc.ReportOpen.Text, Open, enabled: false);
        var dialog = new ContentDialog
        {
            XamlRoot = root.XamlRoot, Title = ignoreOnly ? Loc.Ignore.Text : Loc.ReportTitle.Text,
            CloseButtonText = Loc.ReportClose.Text
        };
        var checks = new List<CheckBox>();
        ImmutableArray<string> SelectedKeys() =>
            [.. devices.Where((_, i) => checks[i].IsChecked == true).Select(d => d.Key)];
        var ignore = Btn(Loc.IgnoreSelected.Text, () =>
        {
            var keys = SelectedKeys();
            if (keys.IsEmpty || checks.Any(c => !c.IsEnabled)) return;
            dialog.Hide();
            Send(new IgnoreUnmatchedDevices(keys));
        }, ignoreOnly ? P.Accent : Inset, ignoreOnly ? P.OnAccent : Ink, height: 28, enabled: false);
        foreach (var device in devices)
        {
            var check = new CheckBox
            {
                Content = Wrap($"{device.LocalName} · {device.Summary} · {Loc.ReportInterfaces.Format(device.Interfaces)}", FSmall, Ink),
                IsChecked = ignoreOnly && devices.Length == 1,
                RequestedTheme = WindowTheme.Requested
            };
            check.Checked += (_, _) => Update();
            check.Unchecked += (_, _) => Update();
            checks.Add(check);
            choices.Children.Add(check);
        }
        model.TextChanged += (_, _) => Update();
        void Show(HardwareReportDraft? value, string message)
        {
            draft = value;
            preview.Text = value?.Json ?? "";
            status.Text = message;
            copy.IsEnabled = save.IsEnabled = open.IsEnabled = value != null;
        }
        async void Update()
        {
            int ticket = ++revision;
            var keys = SelectedKeys();
            ignore.IsEnabled = !keys.IsEmpty;
            if (ignoreOnly) { status.Text = ""; return; }
            Show(null, keys.IsEmpty ? Loc.ReportChoose.Text : "");
            if (keys.IsEmpty) return;
            try
            {
                var reply = await hub.ExecuteAsync(new PrepareHardwareReport(keys, model.Text));
                if (ticket == revision && !closed)
                    Show(reply.Report, reply.Report == null ? Loc.ReportStale.Text : Loc.ReportPreview.Text);
            }
            catch (Exception) { if (ticket == revision && !closed) Show(null, Loc.ReportError.Text); }
        }
        void Observe(HubSnapshot snapshot)
        {
            var current = snapshot.Live?.Protocols?.Unmatched ?? default;
            if (!current.IsDefaultOrEmpty && current.SequenceEqual(devices)) return;
            revision++;
            Show(null, Loc.ReportStale.Text);
            foreach (var check in checks) check.IsEnabled = false;
            model.IsEnabled = ignore.IsEnabled = false;
        }
        void Copy()
        {
            if (draft == null) return;
            try
            {
                var data = new DataPackage();
                data.SetText(draft.Json);
                var options = new ClipboardContentOptions { IsRoamable = false, IsAllowedInHistory = false };
                status.Text = Clipboard.SetContentWithOptions(data, options) ? Loc.ReportCopied.Text : Loc.ReportError.Text;
            }
            catch (Exception) { status.Text = Loc.ReportError.Text; }
        }
        async void Save()
        {
            if (draft is not { } selected) return;
            try
            {
                var picker = new FileSavePicker { SuggestedFileName = "axis-hardware-report" };
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
                picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
                var file = await picker.PickSaveFileAsync();
                if (file == null || closed || selected != draft) return;
                await Windows.Storage.FileIO.WriteBytesAsync(file, System.Text.Encoding.UTF8.GetBytes(selected.Json));
                status.Text = Loc.ReportSaved.Text;
            }
            catch (Exception) { if (!closed) status.Text = Loc.ReportError.Text; }
        }
        async void Open()
        {
            if (draft == null) return;
            try { if (await Windows.System.Launcher.LaunchUriAsync(new Uri(draft.BlankIssueUrl))) return; }
            catch (Exception) { }
            if (!closed) status.Text = Loc.ReportError.Text;
        }
        SnapshotChanged += Observe;
        try
        {
            var selection = V(6, new ScrollViewer { Content = choices, MaxHeight = 136 },
                Wrap(Loc.IgnoreHint.Text, FCaption, Slate), ignore);
            dialog.Content = ignoreOnly ? V(8, selection, status) :
                V(8, Wrap(Loc.ReportHint.Text), selection, model, status,
                    Inner(new ScrollViewer { Content = preview, Height = 150 }, 10, 10), Even(8, copy, save), open);
            Update();
            Observe(state);
            WindowTheme.StyleDialog(dialog);
            await dialog.ShowAsync();
        }
        catch (Exception) { if (!closed) Notify(Loc.ReportError.Text, true); }
        finally { revision++; SnapshotChanged -= Observe; asking = false; }
    }

    void BuildProtocolPackImportRow(StackPanel list)
    {
        if (packImporter == null) return;
        list.Children.Add(Box(V(8, Wrap(Loc.PackOnly.Text), Btn(Loc.PackPick.Text, ImportPack))));
    }

    bool pickingPack;
    async void ImportPack()
    {
        if (pickingPack || asking || closed || packImporter == null) return;
        pickingPack = true;
        try
        {
            var pack = await packImporter.PickAndPreviewAsync(CancellationToken.None);
            if (closed) return;
            if (!pack.Valid)
            {
                if (pack.Error != null) Notify(Loc.PackInvalid.Text, true);
                return;
            }
            var details = V(10, Wrap(Loc.PackOnly.Text, FBody, Ink), T(Loc.PackRecognizes.Text, FSmall, Ink, true),
                new ScrollViewer { MaxHeight = 260, Content = Wrap(string.Join("\n", pack.RecognizedDevices)) });
            if (!await Confirm($"{pack.PackName} · v{pack.Version}", details, Loc.PackConfirm.Text) || closed) return;
            var outcome = await packImporter.ImportAsync(pack, CancellationToken.None);
            if (closed) return;
            if (outcome == Outcome.Applied) Send(new ReloadProtocolPacks());
            else Notify(Loc.PackFailed.Text, true);
        }
        catch (Exception) { if (!closed) Notify(Loc.PackFailed.Text, true); }
        finally { pickingPack = false; }
    }
}
