namespace UniHub.UI;

public sealed partial class MainWindow
{
    (string Device, string Token)? imageUndo;
    bool changingImage;

    void BuildImageActions(StackPanel content, Device device)
    {
        if (imageActions == null) return;
        var row = H(8);
        void Add(string label, Func<Task<DeviceAssetImportResult>> action) =>
            row.Children.Add(Btn(label, async () =>
            {
                if (changingImage) return;
                changingImage = true;
                try
                {
                    var result = await action();
                    if (!result.Ok)
                    {
                        if (result.ErrorCode != "cancel")
                            Notify(result.ErrorCode == "invalid" ? Loc.ImageInvalid.Text : Loc.ImageFailed.Text);
                        return;
                    }
                    imageUndo = result.UndoToken is { } token ? (device.Id, token) : null;
                    if (imageUndo != null) Notify(Loc.ImageRestored.Text);
                    DeviceAssetResolver.RefreshFiles();
                    assetRevision = DeviceAssetResolver.Revision(device);
                    Refresh();
                }
                finally { changingImage = false; }
            }, P.IslandInset, P.OnIslandInset, 30, pad: 12, island: true));

        Add(Loc.PickImage.Text, () => imageActions.PickAndImportAsync(device, CancellationToken.None));
        if (DeviceAssetResolver.Locate(DeviceAssetResolver.Root, DeviceImageRules.Key(device)) != null)
            Add(Loc.RestoreImage.Text, () => imageActions.RestoreDefaultAsync(device, CancellationToken.None));
        else if (imageUndo is { } undo && undo.Device == device.Id)
            Add(Loc.UndoImage.Text, () => imageActions.UndoAsync(undo.Token, CancellationToken.None));
        content.Children.Add(row);
    }
}
