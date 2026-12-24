using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using UniHub.Ipc;
using UniHub.SessionAgent;
using UniHub.Shared;

namespace UniHub.Host;

internal sealed class DesktopSession(bool interactive, string? directory = null) : IDesktopSession
{
    // Cached state only. Unified projection runs under the publication lock.
    public Func<DaemonServiceState>? ReadServiceState { get; init; }
    public DaemonServiceState ServiceState => ReadServiceState?.Invoke() ?? DaemonServiceState.Unknown;
    private readonly SceneRuleStore store = new(directory);
    private ImmutableArray<SceneRule> rules = [];
    public bool? AgentGame { get; private set; }
    public void UpdateGameStatus(bool? fullscreen) => AgentGame = fullscreen;
    public string? Error { get; private set; }

    public ImmutableArray<GameRule> ReadRules()
    {
        try { rules = store.Load(); Error = null; }
        catch (Exception e) when (StorageError(e)) { Error = "无法读取游戏规则，自动切换已暂停"; }
        return [.. rules.Select(r => new GameRule(r.ProcessName, r.SceneId))];
    }

    static bool StorageError(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException;

    public Outcome Edit(EditGameRule edit)
    {
        if (!interactive || string.IsNullOrWhiteSpace(edit.ProcessName)) return Outcome.Invalid;
        string key = SceneRuleStore.Normalize(edit.ProcessName.Trim());
        try
        {
            if (key is "" or "." or ".." || key != key.Trim()) return Outcome.Invalid;
            var existing = store.Load();
            var next = existing.RemoveAll(r => SceneRuleStore.Normalize(r.ProcessName).Equals(key, StringComparison.OrdinalIgnoreCase));
            if (edit.SceneId != null) next = next.Add(new(key + ".exe", edit.SceneId));
            store.Save(next);
            return Outcome.Applied;
        }
        catch (Exception e) when (StorageError(e)) { return Outcome.Invalid; }
    }

    public string? ForegroundProcess()
    {
        if (!interactive || !LocalSession.Unlocked()) return null;
        GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
        if (pid == 0) return null;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { return null; }
    }

    public string? ForegroundScene()
    {
        if (Error != null || ForegroundProcess() is not { } process) return null;
        return rules.FirstOrDefault(r => SceneRuleStore.Normalize(r.ProcessName)
            .Equals(process, StringComparison.OrdinalIgnoreCase))?.SceneId;
    }

    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint window, out uint pid);

    // A failed check invalidates this poll. A new poll receives a fresh gate.
    internal sealed class PeripheralGate(string vendor, Func<string, bool> admitted,
        Func<bool> sameConnection, Func<ImmutableArray<Conflict>> conflicts)
    {
        private bool revoked;
        public string? Warning { get; private set; }

        public bool Check(string id)
        {
            if (revoked || !admitted(id)) return false;
            Warning = conflicts().FirstOrDefault(c => c.VendorKey == vendor)?.Warning;
            revoked = Warning != null || !sameConnection();
            return !revoked && admitted(id);
        }
    }

    public ImmutableArray<Conflict> Conflicts() => DetectConflicts();

    internal static ImmutableArray<Conflict> DetectConflicts()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { names.Add(process.ProcessName); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        if (OperatingSystem.IsWindows())
        {
            try { AddActiveServices(names); }
            catch (System.ComponentModel.Win32Exception)
            {
                // Unknown service state must not authorize a protocol open.
                names.Add("LogitechServiceStatusUnknown");
            }
        }
        return Identify(names);
    }

    // SCM_CONNECT and SERVICE_QUERY_STATUS only. A service may share a process
    // or run without the interactive configuration app.
    private static readonly string[] LogitechServices = ["LGHUBUpdaterService", "LogiOptionsPlusUpdaterService",
        "LogiOptionsPlusService", "LogiRegistryService", "LogiLampArrayService", "Logitech G HUB Updater Service"];

    private static void AddActiveServices(HashSet<string> names)
    {
        var manager = OpenSCManagerW(null, null, 1);
        if (manager == 0) throw new System.ComponentModel.Win32Exception();
        try
        {
            foreach (var name in LogitechServices)
            {
                var service = OpenServiceW(manager, name, 4);
                if (service == 0)
                {
                    if (Marshal.GetLastWin32Error() == 1060) continue; // not installed
                    throw new System.ComponentModel.Win32Exception();
                }
                try
                {
                    if (!QueryServiceStatus(service, out var status)) throw new System.ComponentModel.Win32Exception();
                    if (status.State != 1) names.Add(name); // anything other than stopped
                }
                finally { CloseServiceHandle(service); }
            }
        }
        finally { CloseServiceHandle(manager); }
    }

    [StructLayout(LayoutKind.Sequential, Size = 28)]
    private struct ServiceStatus { public uint Type, State; }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenServiceW(nint manager, string name, uint access);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(nint service, out ServiceStatus status);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(nint handle);

    internal static ImmutableArray<Conflict> Identify(IEnumerable<string> names)
    {
        List<Conflict> matches = [];
        foreach (var name in names.Select(n => n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                     ? n[..^4] : n).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var item = name.ToUpperInvariant() switch
            {
                "ICUE" or "CORSAIR.SERVICE" or "CORSAIRDEVICECONTROLSERVICE" => ("corsair", "外设与内存灯光"),
                "GCC" or "AORUSLCDSERVICE" => ("gigabyte", "主板与显卡灯光"),
                "LGHUB" or "LGHUB_AGENT" or "LGHUB_UPDATER" or "LGHUB_SYSTEM_TRAY" or "LGHUBUPDATERSERVICE"
                    or "LOGITECH G HUB UPDATER SERVICE" => ("logitech", "G HUB 正在管理设备，已暂停 HID++ 查询"),
                "LOGIOPTIONSPLUS" or "LOGIOPTIONSPLUS_AGENT" or "LOGIOPTIONSPLUS_UPDATER"
                    or "LOGIOPTIONSPLUSUPDATERSERVICE" or "LOGIOPTIONSPLUSSERVICE" or "LOGIOPTIONSPLUS_APPBROKER"
                    => ("logitech", "Options+ 正在管理设备，已暂停 HID++ 查询"),
                "LCORE" or "SETPOINT" or "LOGIOPTIONS" or "LOGIOPTIONSMGR" or "LOGIREGISTRYSERVICE"
                    or "LOGILAMPARRAYSERVICE" or "LOGI_LAMPARRAY_SERVICE" or "ONBOARDMEMORYMANAGER"
                    or "ONBOARD MEMORY MANAGER" => ("logitech", "罗技软件正在管理设备，已暂停 HID++ 查询"),
                "LOGITECHSERVICESTATUSUNKNOWN" => ("logitech", "无法确认罗技服务状态，已暂停 HID++ 查询"),
                "VIA" or "VIAL" or "VIAL-GUI" or "VIA HELPER" or "VIAL HELPER" or "QMK TOOLBOX"
                    or "QMK_TOOLBOX" or "QMKTOOLBOX" or "KEYCHRON LAUNCHER"
                    => ("via-raw", "键盘配置工具正在运行，已暂停 VIA 查询"),
                "SIGNALRGB" or "SIGNALRGBDAEMON" => ("rgb", "灯光控制"),
                "L-CONNECT" or "L-CONNECT 3" or "L-CONNECT3" => ("lianli", "风扇与灯光"),
                "FANCONTROL" => ("thermal", "主板与显卡风扇"),
                "LEDKEEPER2" => ("msi", "主板灯光 · HID"),
                "MSI_CENTER_SERVICE" or "MSI_CENTRAL_SERVICE" or "MSI.CENTRALSERVER" => ("msi", "主板 · 传感器与灯光"),
                "INZONEHUB" => ("sony", "耳机与显示器"),
                "ULANZIDECK" => ("ulanzi", "按键台"),
                "OPENRGB" => ("msi", "主板与内存灯光"),
                "ARMOURYCRATE" or "LIGHTINGSERVICE" => ("asus rog", "键盘与接收器"),
                _ when name.StartsWith("Razer", StringComparison.OrdinalIgnoreCase) => ("razer", "鼠标与接收器"),
                _ => ("", "")
            };
            if (item.Item1.Length != 0) matches.Add(new(
                LogitechServices.Contains(name, StringComparer.OrdinalIgnoreCase) || name == "LogitechServiceStatusUnknown"
                    ? name : name + ".exe", item.Item1, item.Item2));
        }
        return [.. matches];
    }
}
