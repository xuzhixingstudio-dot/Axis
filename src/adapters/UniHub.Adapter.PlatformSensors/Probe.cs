using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;

namespace UniHub.Adapter.PlatformSensors;

public interface IReadOnlySensorSource
{
    IEnumerable<Sensor> Read();
}

public static class Probe
{
    [SupportedOSPlatform("windows")]
    public static IEnumerable<ushort> GraphicsProducts()
    {
        const string prefix = @"PCI\VEN_10DE&DEV_";
        foreach (var row in Query("Win32_VideoController", ["PNPDeviceID"]))
            if (row[0] is { } path && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                path.Length >= prefix.Length + 4 && ushort.TryParse(path.AsSpan(prefix.Length, 4),
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var product))
                yield return product;
    }

    public static Sample Capture(IReadOnlySensorSource? sensors = null)
    {
        if (!OperatingSystem.IsWindows()) return new(Error: "WindowsRequired");
        return ReadWindows(sensors, false, out _);
    }

    public static Sample CaptureDaemon() => CaptureDaemon(out _);

    // A skip is independent of CPU / published sensor health.
    public static Sample CaptureDaemon(out string? superIoDiagnostic)
    {
        superIoDiagnostic = null;
        return OperatingSystem.IsWindows()
            ? ReadWindows(null, true, out superIoDiagnostic) : new(Error: "WindowsRequired");
    }

    // Separate from CaptureDaemon: creating the controller neither writes nor takes ownership.
    internal static Nct6687FanController? OpenFanController(NctFan channel)
    {
        var sample = CaptureDaemon();
        if (!sample.Elevated || sample.PawnIoRunning != true || sample.Sensors?.Any(s =>
                s is { Name: "NCT6687", Kind: "ChipId", Value: 0xD592, Hardware: "board" }) != true ||
            !Nct6687PawnIoReader.Matches(sample.Manufacturer, sample.Board)) return null;
        return new(channel, new(), TimeProvider.System,
            notify => new NctPowerNotifications(notify));
    }

    [SupportedOSPlatform("windows")]
    private static Sample ReadWindows(IReadOnlySensorSource? sensors, bool daemon, out string? superIoDiagnostic)
    {
        using var identity = WindowsIdentity.GetCurrent();
        bool elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        var boards = Query("Win32_BaseBoard", ["Manufacturer", "Product", "Model"]);
        var board = boards.Count == 1 ? boards[0] : null;
        var processors = Query("Win32_Processor", ["Name"]);
        var cpu = processors.FirstOrDefault();
        var bios = Query("Win32_BIOS", ["SMBIOSBIOSVersion", "ReleaseDate"]).FirstOrDefault();
        var drivers = Query("Win32_SystemDriver", ["State"], "Name = 'PawnIO'");
        bool pawn = drivers.Any(row => row[0] == "Running");
        var display = Query("Win32_VideoController", ["Name", "PNPDeviceID"])
            .FirstOrDefault(r => r[1]?.StartsWith(@"PCI\VEN_10DE", StringComparison.OrdinalIgnoreCase) == true);

        Sensor[] readings = [];
        try
        {
            readings = PawnSensors.Capture(elevated, pawn, () => (sensors ?? new PublishedSensors(daemon)).Read());
        }
        catch (Exception e) when (e is UnauthorizedAccessException or COMException or IOException)
        {
            // A missing publisher must not suppress the independent signed PawnIO read.
        }
        string? error = daemon && elevated && !pawn
            ? drivers.Count == 0 ? "PawnIoNotInstalled" : "PawnIoNotRunning" : null;

        superIoDiagnostic = null;
        var sample = new Sample(
            Manufacturer: board?[0], Board: board?[1], Cpu: cpu?[0],
            BiosVersion: bios?[0], BiosDate: Codec.ParseDate(bios?[1]),
            Elevated: elevated, PawnIoRunning: pawn,
            Drives: ReadNvme(daemon), Pcie: display == null ? null : ReadLink(display),
            Sensors: readings, Error: error);
        if (!daemon) return sample;

        var platform = Identify(board, processors);
        sample = ReadApprovedCpu(sample, platform, PawnSensors.ReadCpu);
        return ReadBoard(sample, platform.Board, static () => new SignedLpcIo(), "", out superIoDiagnostic);
    }

    internal static Sample ReadApprovedCpu(Sample sample, PlatformIdentity platform, Func<CpuProfile, Sensor[]> read)
    {
        if (!sample.Elevated || sample.PawnIoRunning != true || platform.Profile is not { } profile) return sample;
        var (readings, error) = WithCpu(sample.Sensors ?? [], () => read(profile));
        return sample with { Sensors = readings, Error = error, CpuProfile = profile };
    }

    [SupportedOSPlatform("windows")]
    internal static PlatformIdentity Identify()
    {
        var boards = Query("Win32_BaseBoard", ["Manufacturer", "Product", "Model"]);
        return Identify(boards.Count == 1 ? boards[0] : null, Query("Win32_Processor", ["Name"]));
    }

    [SupportedOSPlatform("windows")]
    private static PlatformIdentity Identify(string?[]? board, List<string?[]> processors)
    {
        var systems = Query("Win32_ComputerSystem",
            ["Manufacturer", "Model", "SystemFamily", "PCSystemTypeEx", "DomainRole"]);
        var enclosures = Query("Win32_SystemEnclosure", ["ChassisTypes"]);
        return new(BoardInfo(board, systems, enclosures), processors.Count == 1 ? processors[0][0] : null,
            CpuIdentity.Current());
    }

    internal static BoardIdentity BoardInfo(string?[]? board, List<string?[]> systems, List<string?[]> enclosures)
    {
        // A missing or ambiguous system record cannot rule out a guest or server.
        if (systems.Count != 1 || systems[0].All(string.IsNullOrWhiteSpace)) return default;
        var system = systems[0];
        return new(board?[0], board?[1], board?[2], system[0], system[1], system[2], system[3], system[4],
            string.Join(",", enclosures.Select(e => e[0])));
    }

    internal static Sample ReadBoard(Sample sample, BoardIdentity board, Func<ILpcIo> open, string suffix,
        out string? diagnostic)
    {
        var approval = BoardApprovalPolicy.Evaluate(board);
        diagnostic = null;
        if (approval.Path == SuperIoPath.Unapproved)
        {
            diagnostic = $"SuperIoUnapproved.{approval.Reason}";
            System.Diagnostics.Trace.TraceInformation(diagnostic);
            // Codec suppresses sensor metrics on an unknown error. Keep good readings
            // intact and expose the separate diagnostic even with a healthy CPU.
            return Codec.Complete(sample) ? sample : sample with { Error = diagnostic };
        }
        if (!sample.Elevated || sample.PawnIoRunning != true) return sample;

        Sensor[] published = sample.Sensors ?? [];
        var merged = approval.Path switch
        {
            SuperIoPath.Nct6687 => WithBoard(published, new Nct6687PawnIoReader(open, suffix).Read),
            SuperIoPath.Nct679x => WithBoard(published, new Nct679xPawnIoReader(approval, open, suffix).Read),
            SuperIoPath.Ite => WithBoard(published, new IteSuperIoPawnIoReader(approval, open, suffix).Read),
            _ => published
        };
        var error = sample.Error;
        if (approval.Path == SuperIoPath.Nct6687 && ReferenceEquals(merged, published))
            error ??= "Nct6687ReadUnavailable";
        return sample with { Sensors = merged, Error = error };
    }

    internal static Sensor[] WithBoard(Sensor[] published, Func<Sensor[]> read)
    {
        try
        {
            var direct = read();
            // Prefer the direct sample. Do not enumerate the same physical fans twice.
            if (direct.Length > 0)
                return [.. published.Where(p => p.Hardware != "board" || !direct.Any(s =>
                    s.Kind == p.Kind && (s.Name == p.Name || s.Name == "Pump Fan" && p.Name == "Pump Fan #1"))), .. direct];
        }
        catch (Exception e) when (Nct6687PawnIoReader.Unavailable(e)) { }
        return published;
    }

    internal static (Sensor[] Readings, string? Error) WithCpu(Sensor[] published, Func<IEnumerable<Sensor>> read)
    {
        try
        {
            var direct = read().ToArray();
            if (direct.Length > 0) return ([.. published, .. direct], null);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or COMException or IOException or Win32Exception or
            TypeInitializationException or IndexOutOfRangeException or WaitHandleCannotBeOpenedException)
        {
            // Retain independently published sensors even if the direct read failed.
        }
        return (published, "PawnIoReadUnavailable");
    }

    [SupportedOSPlatform("windows")]
    private static Drive[] ReadNvme(bool daemon)
    {
        const string storage = @"root\Microsoft\Windows\Storage";
        // Only MSFT_Disk.Number identifies a PhysicalDrive. Provider-specific DeviceId is not a disk number.
        List<string?[]> Disks(string table, string id) => Query(table,
            daemon ? [id, "HealthStatus"] : [id, "FriendlyName", "HealthStatus"], "BusType = 17", storage);
        var disks = Disks("MSFT_Disk", "Number");
        bool numbered = disks.Count > 0;
        if (!numbered) disks = Disks("MSFT_PhysicalDisk", "DeviceId");
        var counters = Query("MSFT_StorageReliabilityCounter", ["DeviceId", "Temperature", "Wear"],
            scope: storage);
        static int? Number(string? value) => int.TryParse(value, out var n) ? n : null;
        return disks.OrderBy(row => Number(row[0])).Select(row =>
        {
            var match = counters.FirstOrDefault(c => c[0] != null && c[0] == row[0]);
            var fallback = new Drive(daemon ? null : row[1], Number(row[^1]), Number(match?[1]), Number(match?[2]));
            return numbered && uint.TryParse(row[0], out uint number)
                ? NvmeTempProbe.Read(fallback, () => NvmeTempProbe.Query(number)) : fallback;
        }).ToArray();
    }

    // Read only data already published by LHM. Never start a service or open hardware.
    [SupportedOSPlatform("windows")]
    private sealed class PublishedSensors(bool daemon) : IReadOnlySensorSource
    {
        public IEnumerable<Sensor> Read()
        {
            const string branches = "Parent LIKE '/amdcpu/%' OR Parent LIKE '/lpc/%' OR Parent LIKE '/motherboard%' " +
                "OR Parent LIKE '/dimm/%' OR Parent LIKE '/memory/dimm/%'";
            foreach (var row in Query("Sensor", ["Name", "SensorType", "Value", "Parent"], daemon ? branches : null, @"root\LibreHardwareMonitor"))
            {
                if (row[0] is string name && row[1] is string kind &&
                    decimal.TryParse(row[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    // Keep only the hardware class, never the provider's instance path.
                    if (daemon)
                    {
                        if (Published(name, kind, value, row[3]) is { } reading) yield return reading;
                    }
                    else
                    {
                        var hardware = row[3]?.TrimStart('/').Split('/')[0].ToLowerInvariant();
                        yield return new(name, kind, value, hardware is "amdcpu" or "dimm" ? hardware : null);
                    }
                }
            }
        }
    }

    internal static Sensor? Published(string name, string kind, decimal value, string? parent)
    {
        if (kind == "ChipId") return null; // Only the direct Super I/O probe can attest the chip.
        var path = parent?.Trim('/').ToLowerInvariant().Split('/');
        string? hardware = path switch
        {
            ["amdcpu", ..] => "amdcpu",
            ["lpc" or "motherboard", ..] => "board",
            ["dimm", ..] or ["memory", "dimm", ..] => "dimm",
            _ => null
        };
        return hardware == null ? null : new(name, kind, value, hardware);
    }

    [SupportedOSPlatform("windows")]
    public static string[] AttachedAccessories()
    {
        Dictionary<string, string> devices = new()
        {
            ["0DB0&PID_0076"] = "MYSTIC LIGHT", ["0DB0&PID_84DF"] = "DYNAMIC DASHBOARD III",
            ["1A2C&PID_151D"] = "TCOMAS LX800", ["2207&PID_0019"] = "Ulanzi"
        };
        var filter = string.Join(" OR ", devices.Keys.Select(id => $"DeviceID LIKE 'USB%VID_{id}%'"));
        var rows = Query("Win32_PnPEntity", ["DeviceID"], $"Present = True AND ({filter})");
        return [.. devices.Where(p => rows.Any(r => r[0]?.StartsWith(@"USB\VID_" + p.Key,
            StringComparison.OrdinalIgnoreCase) == true)).Select(p => p.Value)];
    }

    [SupportedOSPlatform("windows")]
    private static List<string?[]> Query(string table, string[] fields, string? filter = null,
        string scope = @"root\cimv2")
    {
        List<string?[]> result = [];
        var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
        if (type == null) return result;
        dynamic? locator = null, service = null, rows = null;
        try
        {
            locator = Activator.CreateInstance(type)!;
            service = locator.ConnectServer(".", scope);
            var query = $"SELECT {string.Join(",", fields)} FROM {table}";
            if (filter != null) query += " WHERE " + filter;
            rows = service.ExecQuery(query);
            foreach (dynamic row in rows)
            {
                // Restricted storage providers may return an empty COM dispatch.
                if (row is null) break;
                dynamic properties = row.Properties_;
                try
                {
                    var values = new string?[fields.Length];
                    for (int i = 0; i < fields.Length; i++)
                    {
                        dynamic property = properties.Item(fields[i]);
                        try
                        {
                            object? v = property.Value;
                            if (v is not null and not DBNull)
                                values[i] = WmiValue(v);
                        }
                        finally { Marshal.ReleaseComObject(property); }
                    }
                    result.Add(values);
                }
                finally
                {
                    Marshal.ReleaseComObject(properties);
                    Marshal.ReleaseComObject(row);
                }
            }
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException)
        {
            // WMI namespaces have separate ACLs. Missing data stays absent.
        }
        finally
        {
            if (rows != null) Marshal.ReleaseComObject(rows);
            if (service != null) Marshal.ReleaseComObject(service);
            if (locator != null) Marshal.ReleaseComObject(locator);
        }
        return result;
    }

    internal static string? WmiValue(object value) => value is Array array
        ? string.Join(",", array.Cast<object>().Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)))
        : Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim();

    private static Link? ReadLink(string?[] display)
    {
        if (display[1] is not string id || CM_Locate_DevNodeW(out uint node, id, 0) != 0) return null;
        uint? Property(uint pid)
        {
            // Windows SDK pciprop.h: DEVPKEY_PciDevice_{Current,Max}Link{Speed,Width}.
            var key = new PropertyKey { Format = new("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62"), Id = pid };
            uint size = sizeof(uint);
            return CM_Get_DevNode_PropertyW(node, in key, out uint type, out uint value, ref size, 0) == 0
                && size == sizeof(uint) && type == 7 && value > 0 ? value : null;
        }
        return new(display[0], Property(9), Property(10), Property(11), Property(12));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string instance, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, in PropertyKey key, out uint type,
        out uint data, ref uint size, uint flags);
}
