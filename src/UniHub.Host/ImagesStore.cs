using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UniHub.UI;

namespace UniHub.Host;

internal static class ImagesStore
{
    // A private NTFS stream travels with the atomic rename. It protects unrelated same-name
    // files from replacement or recycling, and never adds metadata to the PNG itself.
    static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "UniHub", "assets", "devices");

    internal static void CheckPath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.AsSpan(2).Contains(':') ||
            !string.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            throw new IOException();
        for (DirectoryInfo? parent = Directory.GetParent(path); parent != null; parent = parent.Parent)
            if ((parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException();
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException();
    }

    static string Destination(string key)
    {
        if (!Regex.IsMatch(key, @"\Acustom_[0-9a-f]{32}\z") || !Path.IsPathFullyQualified(Root) || Root.StartsWith(@"\\"))
            throw new IOException();
        var folders = new Stack<DirectoryInfo>();
        for (var folder = new DirectoryInfo(Root); folder != null; folder = folder.Parent)
            folders.Push(folder);
        foreach (var folder in folders)
        {
            if (!folder.Exists) folder.Create();
            if ((File.GetAttributes(folder.FullName) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        }
        return Path.Combine(Root, key + ".png");
    }

    static (byte[] Png, bool Transparent) ReadCopy(string path)
    {
        CheckPath(path);
        using var file = File.OpenRead(path);
        if (file.Length is < 33 or > DeviceImageRules.MaxOutput) throw new IOException();
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        using var receipt = File.OpenRead(path + DeviceImageRules.Receipt);
        return (bytes, DeviceImageRules.ReadStamp(bytes, receipt));
    }

    internal static void Write(string key, byte[] png, bool transparent, bool replace)
    {
        var target = Destination(key);
        var temp = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".tmp");
        var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                output.Write(png);
                output.Flush(true);
            }
            CheckPath(temp);
            using (var marker = new FileStream(temp + DeviceImageRules.Receipt, FileMode.CreateNew, FileAccess.Write))
            {
                marker.Write(DeviceImageRules.Stamp(png, transparent));
                marker.Flush(true);
            }
            bool overwrite = replace && File.Exists(target);
            if (overwrite) ReadCopy(target);
            CheckPath(temp);
            File.Move(temp, target, overwrite);
        }
        catch
        {
            // Only the temporary file created above. Never delete an existing image.
            CheckPath(temp);
            File.Delete(temp);
            throw;
        }
    }

    internal static (byte[] Png, bool Transparent) Recycle(string key, nint hwnd)
    {
        var path = Destination(key);
        var image = ReadCopy(path);
        var operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(
            new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"), true)!)!;
        try
        {
            // FOFX_RECYCLEONDELETE | FOFX_EARLYFAIL | FOF_NOERRORUI | FOF_SILENT.
            // Do not allow silent permanent deletion or fall back to File.Delete.
            operation.SetOperationFlags(0x80000 | 0x100000 | 0x400 | 0x4);
            operation.SetOwnerWindow(hwnd);
            var iid = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            SHCreateItemFromParsingName(path, 0, ref iid, out var item);
            try
            {
                operation.DeleteItem(item, 0);
                operation.PerformOperations();
                operation.GetAnyOperationsAborted(out bool aborted);
                if (aborted || File.Exists(path)) throw new IOException();
            }
            finally { Marshal.ReleaseComObject(item); }
        }
        finally { Marshal.ReleaseComObject(operation); }
        return image;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false, ExactSpelling = true)]
    static extern void SHCreateItemFromParsingName(string path, nint context, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem { }

    // Keep the native vtable order, including unused slots.
    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOperation
    {
        void Advise();
        void Unadvise();
        void SetOperationFlags(uint flags);
        void SetProgressMessage();
        void SetProgressDialog();
        void SetProperties();
        void SetOwnerWindow(nint hwnd);
        void ApplyPropertiesToItem();
        void ApplyPropertiesToItems();
        void RenameItem();
        void RenameItems();
        void MoveItem();
        void MoveItems();
        void CopyItem();
        void CopyItems();
        void DeleteItem(IShellItem item, nint sink);
        void DeleteItems();
        void NewItem();
        void PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
