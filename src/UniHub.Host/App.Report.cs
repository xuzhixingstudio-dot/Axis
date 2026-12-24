using UniHub.Core.Protocols;
using UniHub.Shared;
using Windows.Storage.Pickers;

namespace UniHub.Host;

public partial class App
{
    static partial void AddPackImporter(Func<nint> owner, ref IProtocolPackImporter? importer)
    {
        importer = new ProtocolPackImport(async token =>
        {
            var picker = new FileOpenPicker();
            WinRT.Interop.InitializeWithWindow.Initialize(picker, owner());
            picker.FileTypeFilter.Add(".json");
            var file = await picker.PickSingleFileAsync();
            token.ThrowIfCancellationRequested();
            return file?.Path;
        });
    }
}
