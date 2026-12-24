namespace UniHub.Shared;

public sealed record DeviceAssetImportResult(bool Ok, string? AssetKey, bool HasTransparency,
    string? ErrorCode, string? UndoToken);

// The host owns the picker and paths. Restore uses the recycle bin and returns
// an opaque undo token scoped to the current interactive session.
public interface IDeviceAssetActions
{
    Task<DeviceAssetImportResult> PickAndImportAsync(Device device, CancellationToken cancellationToken);
    Task<DeviceAssetImportResult> RestoreDefaultAsync(Device device, CancellationToken cancellationToken);
    Task<DeviceAssetImportResult> UndoAsync(string undoToken, CancellationToken cancellationToken);
}
