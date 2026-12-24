using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using UniHub.Shared;

namespace UniHub.Core.Protocols;

public sealed class ProtocolPackImport(Func<CancellationToken, Task<string?>> pick,
    string? userDirectory = null) : IProtocolPackImporter
{
    private const int Limit = 128 * 1024;
    private sealed record Pending(ProtocolPackImportPreview Preview, byte[] Bytes);
    private Pending? pending;
    private readonly Lock gate = new();
    private int generation;

    public async Task<ProtocolPackImportPreview> PickAndPreviewAsync(CancellationToken cancellationToken)
    {
        int ticket;
        lock (gate) { pending = null; ticket = ++generation; }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = await pick(cancellationToken);
            if (path == null) return new(false, "", null, [], null);
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            using var directories = new LocalDirectories(Path.GetDirectoryName(path)!, false);
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 ||
                Path.GetFileName(path).Contains(':')) throw new InvalidDataException();
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true);
            long length = file.Length;
            if (length is <= 0 or > Limit) throw new InvalidDataException();
            var bytes = new byte[length];
            await file.ReadExactlyAsync(bytes, cancellationToken);
            if (file.ReadByte() != -1) throw new InvalidDataException();
            _ = new UTF8Encoding(false, true).GetCharCount(bytes);
            var pack = DevicePackParser.Parse(bytes, PackSource.User);
            if (pack.Rules.Any(r => r.Permission != "read" || !r.DeclarativeControls.IsEmpty ||
                r.Capabilities.Any(c => !V1Capability(c))))
                throw new InvalidDataException();
            var preview = new ProtocolPackImportPreview(true, pack.Id, "1",
                [.. pack.Rules.Select(Describe).Distinct()], null);
            cancellationToken.ThrowIfCancellationRequested();
            lock (gate)
            {
                if (ticket != generation) return new(false, "", null, [], null);
                pending = new(preview, bytes);
            }
            return preview;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return new(false, "", null, [], "invalid");
        }
    }

    // The parser also knows newer host capabilities. Imports must stay within the published v1 schema.
    private static bool V1Capability(CapabilityId id) => id is
        CapabilityId.Battery or CapabilityId.Dpi or CapabilityId.PollingRate or CapabilityId.MouseSensor or
        CapabilityId.PowerManagement or CapabilityId.Anc or CapabilityId.AudioBalance or CapabilityId.Eq or
        CapabilityId.DisplayDdc or CapabilityId.Telemetry or CapabilityId.FanCurve or CapabilityId.GpuPowerLimit or
        CapabilityId.PowerPlan or CapabilityId.PlatformNetwork or CapabilityId.Rgb or CapabilityId.RapidTrigger or
        CapabilityId.OnboardRemap or CapabilityId.OnboardProfile or CapabilityId.SwitchDebounce or CapabilityId.AudioRouting or
        CapabilityId.DisplayTopology or CapabilityId.GamepadTuning or CapabilityId.AdaptiveTrigger or
        CapabilityId.DisplayNetworkControl or CapabilityId.Sidetone or CapabilityId.LowBattery or CapabilityId.ReceiverIndicators;

    private static string Describe(DeviceRule rule)
    {
        string identity = rule.DisplayEdid ?? (rule.ChipId is { } chip ? $"{chip:X4}" :
            rule.Vid is { } vid ? $"{vid:X4}:{rule.Pid?.ToString("X4") ?? "*"}" : "*");
        return string.Join(" · ", new[] { rule.Model, rule.ProtocolFamily, identity }.OfType<string>());
    }

    public async Task<Outcome> ImportAsync(ProtocolPackImportPreview preview, CancellationToken cancellationToken)
    {
        byte[] bytes;
        lock (gate)
        {
            if (pending == null || !ReferenceEquals(preview, pending.Preview)) return Outcome.Invalid;
            bytes = pending.Bytes;
            pending = null;
        }
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            string root = userDirectory ?? Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "UniHub", "packs");
            using var directories = new LocalDirectories(root, true);
            if (new DevicePackLoader(userDirectory: root).Load().Packs.Any(p => p.Id == preview.PackName))
                return Outcome.Locked;
            // Parser restricts the id to ASCII letters, digits and hyphens. Prefix also avoids DOS device names.
            string target = Path.Combine(root, $"axis-{preview.PackName}.json");
            string temp = Path.Combine(root, $"{Guid.NewGuid():N}.tmp");
            bool created = false;
            try
            {
                await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                {
                    created = true;
                    await file.WriteAsync(bytes, cancellationToken);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temp, target);
                created = false;
                return Outcome.Applied;
            }
            finally { if (created) File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or NotSupportedException) { return Outcome.Locked; }
    }

    // Refuse junctions in any ancestor. Hold Windows directories without delete sharing
    // so an ancestor cannot be renamed out from under the checked path during publication.
    private sealed class LocalDirectories : IDisposable
    {
        private readonly List<SafeFileHandle> handles = [];

        internal LocalDirectories(string path, bool create)
        {
            if (!Path.IsPathFullyQualified(path) || path.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
                throw new InvalidDataException();
            string current = Path.GetPathRoot(path)!;
            if (OperatingSystem.IsWindows() && new DriveInfo(current).DriveType == DriveType.Network)
                throw new InvalidDataException();
            var parts = path[current.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            if ((create && parts.Length == 0) || parts.Any(p => p.Contains(':') || p.EndsWith('.') || p.EndsWith(' ')))
                throw new InvalidDataException();
            try
            {
                foreach (var part in parts)
                {
                    current = Path.Combine(current, part);
                    if (create && !Directory.Exists(current)) Directory.CreateDirectory(current);
                    if (OperatingSystem.IsWindows())
                    {
                        // BACKUP_SEMANTICS | OPEN_REPARSE_POINT
                        var handle = CreateFileW(current, 0, FileShare.ReadWrite, 0, FileMode.Open, 0x02200000, 0);
                        handles.Add(handle);
                        if (handle.IsInvalid) throw new IOException();
                    }
                    if ((File.GetAttributes(current) & (FileAttributes.ReparsePoint | FileAttributes.Directory))
                        != FileAttributes.Directory) throw new InvalidDataException();
                }
            }
            catch { Dispose(); throw; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
            nint security, FileMode mode, uint flags, nint template);

        public void Dispose()
        {
            foreach (var handle in handles) handle.Dispose();
        }
    }
}
