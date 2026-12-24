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

    public ImmutableArray<Conflict> Conflicts()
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
        return Identify(names);
    }

    internal static ImmutableArray<Conflict> Identify(IEnumerable<string> names)
    {
        List<Conflict> matches = [];
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            var item = name.ToUpperInvariant() switch
            {
                "ICUE" or "CORSAIR.SERVICE" or "CORSAIRDEVICECONTROLSERVICE" => ("corsair", "外设与内存灯光"),
                "GCC" or "AORUSLCDSERVICE" => ("gigabyte", "主板与显卡灯光"),
                "LGHUB" or "LGHUB_AGENT" => ("logitech", "鼠标、键盘与接收器"),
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
            if (item.Item1.Length != 0) matches.Add(new(name + ".exe", item.Item1, item.Item2));
        }
        return [.. matches];
    }
}
