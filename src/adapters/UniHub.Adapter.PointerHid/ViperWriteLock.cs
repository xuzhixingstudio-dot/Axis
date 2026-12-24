namespace UniHub.Adapter.PointerHid;

// Both PIDs can address the same physical setting. Keep each fault across
// re-enumeration and process restarts, without storing a path or serial number.
internal sealed class ViperWriteLock(string directory, string name)
{
    private readonly string marker = Path.Combine(directory, name + ".pending");
    private bool failed;
    private FileStream? reservation;

    internal bool Locked => failed || File.Exists(marker);

    // Reserve before SET. Crash, timeout, or unverifiable completion leaves the marker.
    internal bool Begin()
    {
        if (Locked) return false;
        failed = true;
        try
        {
            Directory.CreateDirectory(directory);
            reservation = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            reservation.WriteByte(1);
            reservation.Flush(true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            End();
            return false;
        }
    }

    internal void End()
    {
        reservation?.Dispose();
        reservation = null;
    }

    // Explicit user recovery only. A live writer holds an exclusive handle until readback.
    internal bool Recheck(Func<bool> verify)
    {
        if (!Locked || reservation is not null) return false;
        try
        {
            reservation = new FileStream(marker, FileMode.Open, FileAccess.Read, FileShare.None);
            return reservation.Length == 1 && reservation.ReadByte() == 1 && verify() && Complete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        finally { End(); }
    }

    internal bool Complete()
    {
        try
        {
            End();
            File.Delete(marker);
            failed = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
