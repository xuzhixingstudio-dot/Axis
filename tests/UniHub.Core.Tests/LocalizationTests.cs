using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using UniHub.UI;

namespace UniHub.Core.Tests;

[CollectionDefinition("UI language", DisableParallelization = true)]
public sealed class LanguageCollection;

[Collection("UI language")]
public sealed class LocalizationTests
{
    static string Folder([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, "../../src/UniHub.UI");

    [Fact]
    public void EveryCompiledPairHasTwoLanguagesAndTheSameArguments()
    {
        var entries = typeof(Loc).GetFields(BindingFlags.Static | BindingFlags.NonPublic)
            .Where(f => f.FieldType == typeof(Loc.Entry)).ToArray();
        Assert.True(entries.Length > 1300);
        foreach (var field in entries)
        {
            var word = (Loc.Entry)field.GetValue(null)!;
            Assert.False(string.IsNullOrWhiteSpace(word.Zh), field.Name);
            Assert.False(string.IsNullOrWhiteSpace(word.En), field.Name);
            Assert.DoesNotContain("UniHub", word.Zh);
            Assert.DoesNotContain("UniHub", word.En);
            Assert.Matches(@"[\u3400-\u9fff]", word.Zh);
            Assert.DoesNotMatch(@"[\u3400-\u9fff]", word.En);
            static string[] Holes(string s) => [.. Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Order()];
            Assert.Equal(Holes(word.Zh), Holes(word.En));
            var values = Enumerable.Repeat<object>("sample", Holes(word.Zh).Length).ToArray();
            Assert.NotEmpty(string.Format(word.Zh, values));
            Assert.NotEmpty(string.Format(word.En, values));
        }
    }

    [Fact]
    public void NoLocalizedSubstringRoutingOrResourceFiles()
    {
        Assert.Empty(Directory.GetFiles(Folder(), "*.resw", SearchOption.TopDirectoryOnly));
        foreach (string path in Directory.GetFiles(Folder(), "*.cs"))
        {
            var source = File.ReadAllText(path);
            Assert.DoesNotMatch("""\.(Contains|StartsWith|EndsWith|IndexOf)\(\s*["'][^"'\r\n]*[\u3400-\u9fff]""", source);
            if (!Path.GetFileName(path).StartsWith("Loc.") && !path.EndsWith("Appearance.cs"))
                Assert.DoesNotMatch(@"[\u3400-\u9fff]", source);
        }
    }

    [Fact]
    public void OnlyToolsOffersLanguageSelectionIncludingInServiceView()
    {
        // WinUI cannot be opened on the portable test target. Check the shell wiring here.
        var window = File.ReadAllText(Path.Combine(Folder(), "MainWindow.cs"));
        string Method(string signature)
        {
            var start = window.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, signature);
            return window[start..window.IndexOf("\n    }", start, StringComparison.Ordinal)];
        }
        var bar = Method("Element TopBar()");
        Assert.DoesNotContain("Language", bar, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("English", bar);
        Assert.Contains("actions.Children.Add(ToolMenu());", bar);
        Assert.Contains("actions.Children.Add(theme);", bar);

        var tools = Method("Element ToolMenu()");
        Assert.Contains("flyout.Opening", tools);
        Assert.Contains("Loc.InterfaceLanguage.Text", tools);
        Assert.Contains("(Loc.LanguageName.Zh, Loc.Current == Language.Zh, () => Choose(Language.Zh))", tools);
        Assert.Contains("(Loc.LanguageName.En, Loc.Current == Language.En, () => Choose(Language.En))", tools);
        Assert.Matches(@"menu\.Children\.Add\(row\);\s+if \(daemon\) return;", tools);
        Assert.Matches(@"flyout\.Hide\(\);\s+SetLanguage\(language\);", tools);
        Assert.Contains("Loc.SafetyDiagnostics.Text", tools);
        Assert.Contains("OpenFirmwareCenter", tools);
        Assert.Contains("ToggleBattery", tools);

        var change = Method("void SetLanguage(Language language)");
        Assert.Contains("settings with { Language = language }", change);
        Assert.Contains("Loc.Select(settings);", change);
        Assert.Contains("Build();", change);
        Assert.Contains("SaveSettings();", change);
    }

    [Theory]
    [InlineData("zh-Hans", "Zh")]
    [InlineData("zh-TW", "Zh")]
    [InlineData("en-GB", "En")]
    [InlineData("fr-FR", "En")]
    public void FollowsCultureWhenUnset(string culture, string expected) =>
        Assert.Equal(expected, Loc.Default(CultureInfo.GetCultureInfo(culture)).ToString());

    [Fact]
    public void HotSwitchAndSetupPersistWithoutTouchingTheSafetyLedger()
    {
        var dir = Directory.CreateTempSubdirectory("unihub-loc-");
        var previous = Loc.Current;
        try
        {
            var path = Path.Combine(dir.FullName, "UI", "state.json");
            var ledger = Path.Combine(dir.FullName, "state.json");
            File.WriteAllText(ledger, "untouched");
            Assert.Null(UiSettings.Load(path).Language);
            Loc.Select(new(Language.Zh));
            Assert.Equal("工作台", Loc.Dashboard.Text);
            Assert.True(Loc.ShowPlate(Loc.Dashboard.Text, "SYSTEM"));
            Assert.Equal("播放 / 暂停", PointerTuning.Media[0].Name);
            Assert.True(new UiSettings(Language.En, true).Save(path));
            var restored = UiSettings.Load(path);
            Assert.True(restored.SetupDismissed);
            Loc.Select(restored);
            Assert.Equal("Dashboard", Loc.Dashboard.Text);
            Assert.Equal("Play / pause", PointerTuning.Media[0].Name);
            Assert.Equal("Rainbow", ConsoleLabels.Memory(MemoryAction.Rainbow));
            Assert.Equal(MemoryAction.Rainbow, Appearance.Action("彩虹"));
            Assert.False(Loc.ShowPlate(Loc.Dashboard.Text, "SYSTEM"));
            var chinese = restored with { Language = Language.Zh };
            Loc.Select(chinese);
            Assert.Equal("工具", Loc.Tools.Text);
            Assert.True(chinese.Save(path));
            Assert.Equal(new UiSettings(Language.Zh, true), UiSettings.Load(path));
            Assert.Equal("untouched", File.ReadAllText(ledger));
            File.WriteAllText(path, "{");
            Assert.Equal(new UiSettings(), UiSettings.Load(path));
        }
        finally { Loc.Select(new(previous)); dir.Delete(true); }
    }

    [Fact]
    public void WindowTrayBatteryAndSetupFollowLanguageChanges()
    {
        var previous = Loc.Current;
        try
        {
            foreach (var language in new[] { Language.Zh, Language.En, Language.Zh })
            {
                Loc.Select(new(language));
                var english = language == Language.En;
                var brand = english ? "Axis" : "执一";
                Assert.Equal(english ? "Tools" : "工具", Loc.Tools.Text);
                Assert.Equal(english ? "Language" : "语言", Loc.InterfaceLanguage.Text);
                Assert.Equal("简体中文", Loc.Reported(Loc.LanguageName.Zh));
                Assert.Equal("English", Loc.Reported(Loc.LanguageName.En));
                Assert.Equal(brand, Loc.ProductName.Text);
                Assert.Equal(brand, TrayLabels.Tip);
                Assert.Equal(english ? "Open Axis" : "打开执一", TrayLabels.Open);
                Assert.Equal(english ? "Floating battery window" : "悬浮电量窗", TrayLabels.Battery);
                Assert.Equal(english ? "Exit Axis" : "退出执一", TrayLabels.Exit);
                Assert.Equal(english ? "Axis · Battery" : "执一 · 电量", Loc.UniHubBattery.Text);
                Assert.Contains(brand, Loc.PeripheralsAudioAndDisplaysWorkWithoutA.Text);
                Assert.Contains(brand, Loc.UpdateSafety.Text);
                Assert.Equal(english ? "Simulated verification · Axis Demo" : "模拟验签通过 · 执一演示",
                    Loc.SignerBadge("Axis Demo", live: false));
                Assert.Equal(Loc.ToolSigned.Format("Axis Demo"), Loc.SignerBadge("Axis Demo", live: true));
                Assert.Equal(Loc.DaemonMissing.Text, Loc.Reported("未检测到执一后台服务"));
            }
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public void FirmwareMenuAndCatalogFollowHotSwitchWithoutReloading()
    {
        var channels = Firmware.FirmwareCatalog.Load(Path.GetFullPath(Path.Combine(Folder(), "../.."))).Channels;
        var previous = Loc.Current;
        try
        {
            foreach (var language in new[] { Language.Zh, Language.En, Language.Zh })
            {
                Loc.Select(new(language));
                var english = language == Language.En;
                Assert.Equal(english ? "Firmware updates / maintenance" : "固件更新 / 维护", Loc.UpdateMenu.Text);
                Assert.Equal(english ? "Firmware update center" : "固件更新中心", Loc.UpdateCenter.Text);
                Assert.Equal(english ? "Example Pro Controller" : "Example Pro 手柄", Loc.UpdateDevice("Example Pro 手柄"));
                Assert.Equal(english ? "X1 Cooler display" : "X1 水冷副屏", Loc.UpdateDevice("X1 水冷副屏"));
                Assert.Equal(english ? "Windows Dynamic Lighting · LampArray" : "Windows 动态光效 · LampArray",
                    Loc.UpdateDevice("Windows 动态光效 · LampArray"));
                Assert.Equal(english ? "GPU model unavailable" : "GPU 型号不可用", Loc.UpdateDevice("GPU 型号不可用"));
                Assert.Equal("My 设备", Loc.UpdateDevice("My 设备"));
                foreach (var channel in channels)
                {
                    Assert.Equal(english ? channel.TitleEn : channel.TitleZh, Loc.UpdateTitle(channel));
                    Assert.Equal(english ? channel.StepsEn : channel.StepsZh, Loc.UpdateSteps(channel));
                }
            }
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public void DownloadProgressAndFailureReasonsFollowLanguageWithoutRestart()
    {
        var previous = Loc.Current;
        var progress = new FirmwareDownloadProgress(FirmwareDownloadPhase.Downloading, 1048576, 2097152, 1048576);
        try
        {
            foreach (var language in new[] { Language.Zh, Language.En, Language.Zh })
            {
                Loc.Select(new(language));
                var english = language == Language.En;
                Assert.Equal(english ? "Cancel" : "取消下载", Loc.ToolCancel.Text);
                Assert.Equal(english ? "Launch Official Tool" : "启动官方工具", Loc.ToolLaunch.Text);
                Assert.Contains(english ? "MB/s" : "MB/秒", Loc.DownloadStatus(progress));
                Assert.Contains(english ? "Downloaded" : "已下载", Loc.DownloadStatus(progress with { TotalBytes = null }));
                Assert.Contains(english ? "publisher" : "发布者", Loc.DownloadError("SignatureVerificationFailed"));
                Assert.Contains("404", Loc.DownloadError("NotFound"));
                Assert.Equal(english ? "Verified · Demo" : "已验签 · Demo", Loc.ToolSigned.Format("Demo"));
            }
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public async Task BuiltInScenesDeviceLabelsAndConfirmationsUseTheCurrentLanguage()
    {
        using var client = new MockHubClient();
        var snapshot = await client.PullAsync();
        var previous = Loc.Current;
        try
        {
            Loc.Select(new(Language.En));
            foreach (var scene in snapshot.Scenes)
                Assert.DoesNotMatch(@"[\u3400-\u9fff]", Loc.Reported(scene.Name));
            foreach (var device in snapshot.Devices.Values)
                foreach (var finish in device.AvailableColorways)
                    Assert.DoesNotMatch(@"[\u3400-\u9fff]", Loc.Reported(finish.Label));
            Assert.Equal("Custom user label · 我的名字", Loc.Reported("Custom user label · 我的名字"));
            Assert.Equal("Auto · Zero RPM", Loc.Reported("自动 · 零转速"));
            Assert.Contains("Global actuation", Loc.Onboard(new(OnboardField.Actuation, 150)));
            Assert.True(Loc.ShowPlate("CPU 传感器", "SENSOR"));
            Assert.Contains("modules", Appearance.DesktopStatus(snapshot.Devices.Values).Memory);
            Loc.Select(new(Language.Zh));
            Assert.Equal("自动 · 零转速", Loc.Reported("自动 · 零转速"));
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public async Task DeckFormUsesCapabilitiesEvenWhenCaptionsContradictThem()
    {
        using var client = new MockHubClient();
        var devices = (await client.PullAsync()).Devices;
        foreach (var (id, expected) in new[] { ("ulanzi", Accessory.Keys), ("lx800", Accessory.Cooler), ("dashboard-iii", Accessory.Panel) })
        {
            var d = devices[id] with { Model = "水冷按键屏", Label = "Unknown", Details = [] };
            Assert.Equal(expected, UiPolicy.Form(d));
            Assert.Equal(Accessory.Other, UiPolicy.Form(d with { Category = DeviceCategory.Controller }));
        }
    }

    [Fact]
    public async Task MissingSensorsAndUnavailableServicesNeverTriggerSetup()
    {
        using var client = new MockHubClient();
        var mock = (await client.PullAsync());
        Assert.False(UiPolicy.NeedsSetup(mock, false));
        var live = mock with { Live = new([]) { Unified = true } };
        Assert.False(UiPolicy.NeedsSetup(live, false));
        Assert.False(UiPolicy.NeedsSetup(live, true));
        live = live with { Live = live.Live! with { DaemonConnected = true } };
        Assert.False(UiPolicy.NeedsSetup(live, false));
        Assert.False(UiPolicy.NeedsSetup(live with { Live = live.Live! with { Unavailable = ["PawnIoNotRunning"] } }, false));
        Assert.False(UiPolicy.NeedsSetup(live with { Devices = live.Devices.Clear() }, false));
    }

    [Fact]
    public async Task ConflictRequiresMatchingProcessAndReadOnlyDevice()
    {
        using var client = new MockHubClient();
        var mock = (await client.PullAsync());
        var d = mock.Devices.Values.First(x => x.Category == DeviceCategory.Pointer);
        var state = mock with { Conflicts = [new("related.exe", d.VendorKey, ""), new("unrelated.exe", "other", "")] };
        Assert.Empty(UiPolicy.Conflicts(d, state));
        var locked = d with { Capabilities = d.Capabilities.ToImmutableDictionary(k => k.Key, v => v.Value with { Access = Access.Read }) };
        Assert.Equal("related.exe", UiPolicy.Conflicts(locked, state));
        Assert.Empty(UiPolicy.Conflicts(locked with { Connected = false }, state));
        Assert.Empty(UiPolicy.Conflicts(locked with { Handle = HandleState.Released }, state));
        Assert.Empty(UiPolicy.Conflicts(locked, mock with { Conflicts = [] }));
    }

    [Fact]
    public async Task SandboxReloadRecountsOnlyPhysicalDevices()
    {
        using var client = new MockHubClient();
        var devices = (await client.PullAsync()).Devices.Values;
        var preview = UiPolicy.Simulate(devices);
        Assert.True(preview.Exact > 0 && preview.Family > 0);
        Assert.Equal(devices.Count(d => d.Category != DeviceCategory.Session), preview.Exact + preview.Family + preview.Unknown);
        Assert.Equal(preview.Exact + preview.Family, preview.Packs.Sum(p => p.Matches));
        Assert.Equal(0, UiPolicy.Simulate([]).Packs.Sum(p => p.Matches));
    }

    [Theory]
    [InlineData("回读待复验", "暂时无法确认，请重新读取", "Couldn't verify yet — tap Re-read")]
    [InlineData("未连 Daemon", "暂时无法连接后台服务", "Can't reach background service")]
    [InlineData("释放句柄", "交还给原厂软件", "Hand back to vendor app")]
    [InlineData("DDC/CI 读取失败", "显示器未开启外部调光（请在显示器菜单打开 DDC/CI）", "External brightness is off (enable DDC/CI in monitor menu)")]
    [InlineData("Pull-First", "先读取设备当前设置", "Read current settings first")]
    [InlineData("Medium IL", "普通用户权限", "Standard user access")]
    [InlineData("Session 0", "后台服务", "Background service")]
    [InlineData("WHCP", "微软认证", "Microsoft certified")]
    [InlineData("VCP", "显示器设置", "Monitor setting")]
    public void KnownReportsUseExactActionableCopyInBothLanguages(string raw, string zh, string en)
    {
        var previous = Loc.Current;
        try
        {
            Loc.Select(new(Language.Zh));
            Assert.Equal(zh, Loc.Reported(raw));
            Loc.Select(new(Language.En));
            Assert.Equal(en, Loc.Reported(raw));
            Assert.Equal("Personal " + raw, Loc.Reported("Personal " + raw));
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public void OnlySpecificLightingConflictNamesTheOwner()
    {
        Conflict[] conflicts = [new("LEDKeeper2.exe", "msi", ""), new("other.exe", "other", "")];
        var previous = Loc.Current;
        try
        {
            Loc.Select(new(Language.Zh));
            Assert.Equal("检测到 MSI Center 正在占用灯光，关闭后即可接管", Loc.ConflictMessage("ledkeeper2.EXE", conflicts));
            Assert.Equal("检测到 MSI Center 正在占用灯光，关闭后即可接管", Loc.ConflictMessage("MSI_CENTER_SERVICE.exe, LEDKeeper2.exe", conflicts));
            Loc.Select(new(Language.En));
            Assert.Equal("MSI Center is using the lights. Close it to take control.", Loc.ConflictMessage("LEDKeeper2.exe", conflicts));
            Assert.Contains("other.exe", Loc.ConflictMessage("other.exe", conflicts));
            Assert.DoesNotContain("MSI Center", Loc.ConflictMessage("other.exe", conflicts));
        }
        finally { Loc.Select(new(previous)); }
    }

    [Fact]
    public void OrdinaryViewDoesNotExposeServiceOrProtocolTerms()
    {
        // Only public-facing status, action, help and empty-state text. Safety details have their own vocabulary.
        Loc.Entry[] ordinary =
        [
            Loc.Discovered, Loc.ConnectedDevices, Loc.TrySimulation, Loc.ViewingOnly, Loc.ReadyToAdjust,
            Loc.ReadySettings, Loc.ReadyReadings, Loc.WaitingForHardware, Loc.NoDeviceSettings, Loc.LightingOwnerDetected,
            Loc.VerifyReadback, Loc.VerifySomeReadings, Loc.ReadbackUnavailable, Loc.ReadbackMismatch, Loc.ReadAgain,
            Loc.DaemonDisconnected, Loc.ServiceDisconnected, Loc.ServiceOffline, Loc.DaemonDenied, Loc.DaemonLost,
            Loc.DaemonProtocol, Loc.DaemonTimeout, Loc.DaemonStale, Loc.DaemonMissing, Loc.HardwareSessionRelease,
            Loc.Release, Loc.ReleasingTheHandleStopsWritesSavedOnboard, Loc.ReacquireThisDevice, Loc.LiveReadOnlyMode,
            Loc.LiveReadOnlyModeKeepsAllSettings, Loc.PawnIOReadingsUnavailable, Loc.PawnIONotReadySensorsLimited,
            Loc.ReadOnlyScenesLocked, Loc.NoPlaybackDevices, Loc.NoPlaybackEndpointFound, Loc.SelectPlaybackDevice,
            Loc.NoAdjustableDisplays, Loc.NoHeadset, Loc.NoScenes, Loc.TemperatureUnavailable, Loc.BrightnessUnavailable,
            Loc.DataWriteOrReadbackFailedAffectedSettings, Loc.ReadbackUnconfirmedControlsPausedReadingAgainDoes
        ];
        foreach (var entry in ordinary)
            Assert.DoesNotMatch(@"(?i)Pull-First|Medium IL|Session 0|WHCP|\bVCP\b|Daemon|PawnIO|LEDKeeper2|回读|复验|句柄|端点|readback|--mode", entry.Zh + entry.En);
        Assert.Contains("PawnIO", Loc.SignedPawnIODriver.Zh);
        Assert.Contains("VCP", Loc.SimulateAMismatchToLockTheCapability.En);
        Assert.Contains("回读", Loc.ReadbackLab.Zh);
    }

    [Fact]
    public void FirstScreenVisualsUsePaletteAndNoLiteralColors()
    {
        foreach (var name in new[] { "FirstScreenPolicy.cs", "UiPolicy.cs", "Desktop.cs", "Live.cs", "Loc.Human.cs" })
        {
            var source = File.ReadAllText(Path.Combine(Folder(), name));
            Assert.DoesNotMatch("""(?i)"#?[0-9a-f]{6}([0-9a-f]{2})?"|0x[0-9a-f]{6,8}\b|Color\.FromArgb|new SolidColorBrush""", source);
        }
    }
}
