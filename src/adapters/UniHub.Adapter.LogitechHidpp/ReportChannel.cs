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
// A short request can have a long reply, so listen on both for this request only.
internal sealed class WindowsReports : IReports
{
    private readonly FileStream? shortPipe, longPipe;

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

    public ValueTask<byte[]> ReceiveAsync(CancellationToken token) => ReceiveAsync(shortPipe, longPipe, token);

    internal static async ValueTask<byte[]> ReceiveAsync(Stream? shortPipe, Stream? longPipe, CancellationToken token)
    {
        if (shortPipe == null) return await ReadAsync(longPipe!, 20, token).ConfigureAwait(false);
        if (longPipe == null) return await ReadAsync(shortPipe, 7, token).ConfigureAwait(false);

        // No read may survive this exchange. In particular WaitAsync alone would
        // leave a pending native read consuming the next exchange's response.
        using var reads = CancellationTokenSource.CreateLinkedTokenSource(token);
        var first = ReadAsync(shortPipe, 7, reads.Token);
        var second = ReadAsync(longPipe, 20, reads.Token);
        var next = await Task.WhenAny(first, second).ConfigureAwait(false);
        reads.Cancel();
        try { return await next.ConfigureAwait(false); }
        finally
        {
            try
            {
                await (next == first ? second : first).ConfigureAwait(false);
                throw new IOException("Ambiguous simultaneous HID++ replies.");
            }
            catch (OperationCanceledException) when (reads.IsCancellationRequested) { }
        }
    }

    private static async Task<byte[]> ReadAsync(Stream stream, int length, CancellationToken token)
    {
        byte[] data = new byte[length];
        if (await stream.ReadAsync(data.AsMemory(), token).ConfigureAwait(false) != length)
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
