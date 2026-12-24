using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace UniHub.Adapter.LogitechHidpp;

internal interface IReports : IDisposable
{
    bool LongRequests { get; }
    ValueTask SendAsync(byte[] report, CancellationToken token);
    ValueTask<byte[]> ReceiveAsync(CancellationToken token);
}

// Windows exposes the two report sizes as separate top-level collections on many receivers.
// Keep a read pending on the other collection, since a short request can have a long reply.
internal sealed class WindowsReports : IReports
{
    private readonly FileStream? shortPipe, longPipe;
    private Task<byte[]>? shortRead, longRead;

    internal WindowsReports(ushort product, FileStream? shortPipe, FileStream? longPipe)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (shortPipe is null && longPipe is null) throw new ArgumentException("Missing HID++ collection.");
        Validate(shortPipe, product, 7);
        Validate(longPipe, product, 20);
        this.shortPipe = shortPipe;
        this.longPipe = longPipe;
    }

    public bool LongRequests => shortPipe is null;
    public ValueTask SendAsync(byte[] report, CancellationToken token) =>
        (shortPipe ?? longPipe!).WriteAsync(report.AsMemory(), token);

    public async ValueTask<byte[]> ReceiveAsync(CancellationToken token)
    {
        if (shortPipe != null) shortRead ??= ReadAsync(shortPipe, 7);
        if (longPipe != null) longRead ??= ReadAsync(longPipe, 20);
        var next = shortRead == null ? longRead! : longRead == null ? shortRead :
            await Task.WhenAny(shortRead, longRead).WaitAsync(token).ConfigureAwait(false);
        try { return await next.WaitAsync(token).ConfigureAwait(false); }
        finally
        {
            if (next.IsCompleted)
            {
                if (next == shortRead) shortRead = null;
                else longRead = null;
            }
        }
    }

    private static async Task<byte[]> ReadAsync(FileStream stream, int length)
    {
        byte[] data = new byte[length];
        if (await stream.ReadAsync(data.AsMemory()).ConfigureAwait(false) != length)
            throw new EndOfStreamException("HID++ collection disconnected.");
        return data;
    }

    public void Dispose()
    {
        try { shortPipe?.Dispose(); }
        finally { longPipe?.Dispose(); }
    }

    private static void Validate(FileStream? pipe, ushort product, int length)
    {
        if (pipe == null) return;
        var attributes = new Attributes { Size = Marshal.SizeOf<Attributes>() };
        if (!pipe.IsAsync || !pipe.CanRead || !pipe.CanWrite ||
            !HidD_GetAttributes(pipe.SafeFileHandle, ref attributes) ||
            attributes.Vendor != 0x046D || attributes.Product != product ||
            !HidD_GetPreparsedData(pipe.SafeFileHandle, out var descriptor))
            throw new IOException("Invalid HID++ endpoint.");
        try
        {
            if (HidP_GetCaps(descriptor, out var caps) != 0x00110000 ||
                !Probe.Matches(attributes.Vendor, product, caps.Page, caps.Input, caps.Output) ||
                caps.Input != length)
                throw new IOException("Unexpected HID++ report layout.");
        }
        finally { HidD_FreePreparsedData(descriptor); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Attributes { public int Size; public ushort Vendor, Product, Version; }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct Caps { public ushort Usage, Page, Input, Output; }

    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out nint descriptor);
    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(nint descriptor, out Caps caps);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint descriptor);
}
