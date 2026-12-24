using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using UniHub.UI;

namespace UniHub.Core.Tests;

[Collection("UI language")]
public sealed class WindowAndModeTests
{
    static string Source(string file, [CallerFilePath] string path = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "../../src", file));

    [Theory]
    [InlineData(0, 0, 1920, 1008, 1.50, 1920, 1008)]
    [InlineData(0, 0, 1920, 996, 1.75, 1920, 996)]
    [InlineData(0, 0, 1366, 720, 1, 1366, 720)]
    [InlineData(-2560, -120, 2560, 1380, 1.25, 1800, 1125)]
    [InlineData(48, 32, 1872, 1048, 1, 1440, 900)]
    [InlineData(1920, 48, 3840, 2064, 2, 2880, 1800)]
    [InlineData(-1280, 0, 1280, 960, 1.25, 1280, 960)]
    [InlineData(0, -1080, 1920, 1032, 0, 1440, 900)]
    public void OuterBoundsStayCenteredInsidePhysicalWorkArea(int x, int y, int width, int height,
        double scale, int expectedWidth, int expectedHeight)
    {
        var bounds = LayoutPlan.Fit(x, y, width, height, scale);
        Assert.Equal((expectedWidth, expectedHeight), (bounds.Width, bounds.Height));
        Assert.InRange(bounds.X, x, x + width - bounds.Width);
        Assert.InRange(bounds.Y, y, y + height - bounds.Height);
        Assert.InRange(width - bounds.Width - 2 * (bounds.X - x), 0, 1);
        Assert.InRange(height - bounds.Height - 2 * (bounds.Y - y), 0, 1);
    }

    [Theory]
    [InlineData(1920, 1008, 1.50)]
    [InlineData(1920, 996, 1.75)]
    [InlineData(1366, 768, 1)]
    [InlineData(1366, 720, 1)]
    [InlineData(1280, 680, 1.25)]
    [InlineData(1099, 960, 1)]
    [InlineData(900, 490, 1)]
    public void NarrowGivesBothPanesTheFullContentWidth(int width, int height, double scale)
    {
        var bounds = LayoutPlan.Fit(0, 0, width, height, scale);
        var logical = bounds.Width / scale;
        var plan = LayoutPlan.For(logical, bounds.Height / scale);
        Assert.True(plan.Narrow);
        Assert.False(plan.Wide);
        Assert.Equal(0, plan.Inspector);
        Assert.Equal(plan.Body(logical), plan.Stage(logical));
        Assert.Equal(logical, plan.Stage(logical) + 2 * plan.Gutter, 6);
    }

    [Theory]
    [InlineData(1230, 900, 380)]
    [InlineData(1440, 900, 380)]
    [InlineData(2048, 1152, 440)]
    public void LargerWorkspacesRetainTheirInspector(int width, int height, int inspector)
    {
        var plan = LayoutPlan.For(width, height);
        Assert.False(plan.Narrow);
        Assert.Equal(inspector, plan.Inspector);
        Assert.Equal(plan.Body(width), plan.Stage(width) + inspector + LayoutPlan.Gap);
    }

    [Theory]
    [InlineData(AppRunMode.Mock, true, false)]
    [InlineData(AppRunMode.Mock, false, true)]
    [InlineData(AppRunMode.LiveReadOnly, true, true)]
    [InlineData(AppRunMode.LiveReadOnly, false, true)]
    [InlineData(AppRunMode.LiveControl, true, true)]
    [InlineData(AppRunMode.LiveControl, false, true)]
    [InlineData(null, true, true)]
    [InlineData(null, false, true)]
    public void OnlyIsolatedMockCaptureBypassesElection(AppRunMode? mode, bool capture, bool required) =>
        Assert.Equal(required, WindowLifecycle.NeedsInstance(mode, capture));

    private sealed class Client(Func<Task<SafeLeaveResult>> prepare) : ISafeShutdownHubClient
    {
        public int Calls { get; private set; }
        public Task<SafeLeaveResult> PrepareLeaveAsync(CancellationToken ct = default) { Calls++; return prepare(); }
        public ValueTask<HubSnapshot> PullAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public ValueTask<Reply> ExecuteAsync(HubCommand command, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("等待设备操作", "Pending device operations")]
    [InlineData("显示回滚", "Display rollback")]
    [InlineData("试验恢复", "Experiment restore")]
    [InlineData("恢复游戏配置", "Restore game profile")]
    [InlineData("归还自动控制 · gpu", "Restore automatic cooling and power · gpu")]
    [InlineData("释放资源 · audio", "Release device resources · audio")]
    public async Task FailedStepKeepsDeskAndRetryUsesSameClient(string step, string caption)
    {
        var old = Loc.Current;
        try
        {
            var denied = new SafeLeaveResult(false, null, [new("ok", true, "done"), new(step, false, "超时，未确认完成，请重试")], true);
            var receipt = denied;
            var client = new Client(() => Task.FromResult(receipt));
            var current = AppRunMode.LiveControl;
            void Switch() => current = AppRunMode.Mock;
            Assert.Same(denied, await WindowLifecycle.LeaveAsync(client, Switch));
            Assert.Equal(AppRunMode.LiveControl, current);
            Loc.Select(new(Language.En));
            Assert.Equal(caption + " · Timed out. Retry to verify completion.", Loc.LeaveFailure(denied));
            Loc.Select(new(Language.Zh));
            Assert.Equal(step + " · 超时，未确认完成，请重试", Loc.LeaveFailure(denied));
            receipt = new(true, null, []);
            await WindowLifecycle.LeaveAsync(client, Switch);
            Assert.Equal(AppRunMode.Mock, current);
            Assert.Equal(2, client.Calls);
        }
        finally { Loc.Select(new(old)); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CannotCloseBeforeTheReceipt(bool allowed)
    {
        var pending = new TaskCompletionSource<SafeLeaveResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new Client(() => pending.Task);
        int closed = 0;
        var work = WindowLifecycle.LeaveAsync(client, () => closed++);
        Assert.False(work.IsCompleted);
        Assert.Equal(0, closed);
        pending.SetResult(new(allowed, "test", []));
        var result = await work;
        Assert.Equal(allowed, result.Allowed);
        Assert.Equal(allowed ? 1 : 0, closed);
        Assert.Equal(1, client.Calls);
    }

    [Fact]
    public async Task NoForceExitOnExceptionOrCancellation()
    {
        foreach (var error in new Exception[] { new IOException("offline"), new OperationCanceledException("late") })
        {
            var client = new Client(() => Task.FromException<SafeLeaveResult>(error));
            var result = await WindowLifecycle.LeaveAsync(client, () => Assert.Fail("Exit must be denied"));
            Assert.False(result.Allowed);
            Assert.False(result.CanForceIgnore);
            Assert.Equal(error.Message, Assert.Single(result.Steps).Detail);
        }
    }

    [Fact]
    public void EveryFailureIsReportedWithoutSuccessfulSteps()
    {
        var result = new SafeLeaveResult(false, null, [new("display", false, "failed"), new("audio", true, "ok"), new("gpu", false, "offline")]);
        Assert.Equal("display · failed\ngpu · offline", Loc.LeaveFailure(result));
        Assert.Equal("reason", Loc.LeaveFailure(new(false, "reason", default)));
    }

    [Theory]
    [InlineData(AppRunMode.LiveControl, "我的电脑（控制）", "This PC")]
    [InlineData(AppRunMode.LiveReadOnly, "只看不改", "Read-Only")]
    [InlineData(AppRunMode.Mock, "模拟桌台", "Mock Desk")]
    public void ModeCaption(AppRunMode mode, string zh, string en) =>
        Assert.Equal(new Loc.Entry(zh, en), Loc.ModeName(mode));

    [Theory]
    [InlineData("MainWindow.Modes.cs")]
    [InlineData("MainWindow.cs")]
    [InlineData("Commands.cs")]
    [InlineData("LayoutPlan.cs")]
    public void WindowUsesPaletteAndLocalizedCopy(string file)
    {
        var code = Source("UniHub.UI/" + file);
        Assert.DoesNotMatch(@"[\u3400-\u9fff]", code);
        Assert.DoesNotMatch(@"""#?[0-9a-fA-F]{6,8}""|0x[0-9a-fA-F]{6,8}|Colors\.|Color\.FromArgb", code);
    }

    // WinUI wiring checks complement the portable policy tests above.
    [Fact]
    public void BothExitEntrypointsAndPickerUseSameGate()
    {
        var shell = Source("UniHub.UI/MainWindow.cs");
        var modes = Source("UniHub.UI/MainWindow.Modes.cs");
        Assert.Matches(@"menu.Children.Add\(row\);\s+if \(daemon\) return;\s+ModeRows\(", shell);
        Assert.Matches(@"args.Cancel = true;\s+RequestClose\(\);", shell);
        Assert.Contains("window.ToggleBattery, window.RequestClose", Source("UniHub.Host/App.xaml.cs"));
        Assert.Contains("case 3: exit();", Source("UniHub.Host/TrayIcon.cs"));
        Assert.Contains("RequestLeave(next)", modes);
        var header = Source("UniHub.UI/FirstScreenPolicy.cs");
        Assert.Contains("focus = FirstScreenPolicy.Select(state, device);", shell);
        Assert.Matches(@"(?s)if \(!ready\).*?StartupPage\(\); return;.*?head.Children.Add\(FirstScreenHeader\(\)\);", shell);
        Assert.Matches(@"var body = FirstScreenBody\(\);\s+if \(plan.Narrow\) StackPage\(body\);", shell);
        Assert.Matches(@"if \(mode is AppRunMode.LiveControl or AppRunMode.LiveReadOnly\)\s+status = Pair\(status, Btn\(Loc.TryDemoDesk.Text, \(\) => RequestLeave\(AppRunMode.Mock\)", header);
        Assert.Equal(new Loc.Entry("先用模拟桌台试试", "Try Demo Desk"), Loc.TryDemoDesk);
        Assert.Contains("await WindowLifecycle.LeaveAsync(hub", modes);
        Assert.Contains("RequestLeave(next, pause)", modes);
        Assert.DoesNotContain("Close();", Source("UniHub.UI/Commands.cs"));
    }

    [Fact]
    public void DeniedLeaseCanRebuildTitleBarBeforeFirstLayout()
    {
        var shell = Source("UniHub.UI/MainWindow.cs");
        var modes = Source("UniHub.UI/MainWindow.Modes.cs");
        // WinUI may not expose Parent yet when the lease fails right after Activate.
        Assert.DoesNotContain("drag.Parent", shell);
        Assert.Matches(@"dragHost\?\.Children\.Remove\(drag\);\s+head\.Children\.Clear\(\);", shell);
        Assert.Matches(@"dragHost = Columns\(\d+, \(1, drag\)", modes);
        Assert.Equal(2, Regex.Matches(shell, @"dragHost = Columns\(\d+, \(1, drag\)").Count);
    }

    [Fact]
    public void NativeGuardsPrecedeDeviceDiscovery()
    {
        var host = Source("UniHub.Host/App.xaml.cs");
        var guards = Source("UniHub.Host/SingleInstanceGuard.cs");
        Assert.Contains(@"Local\UniHub.Window", guards);
        Assert.Contains("CurrentSessionOnly = true, CurrentUserOnly = true", guards);
        Assert.Contains(@"Global\UniHub.Hardware", guards);
        Assert.Contains("WTSRegisterSessionNotification", guards);
        Assert.Contains("reason is 2 or 4 or 6 or 7", guards);
        Assert.Contains("if (!active) client.Revoke()", host);
        Assert.Matches(@"(?s)HostPrivilegeGuard.CanStart\(\).*WindowLifecycle.NeedsInstance.*OpenDesk\(mode,", host);
        Assert.Matches(@"(?s)if \(tray == null \|\| !minimized\) window.Activate\(\);.*lease.Acquire\(hwnd\).*if \(!client.Ownership.Owned\).*return;.*await client.StartAsync", host);
        Assert.Matches(@"(?s)Ownership\?\.Owned != true.*PeripheralReads.Diagnostics\(\).*LiveAdapters.CreateControlled", host);
    }

    [Fact]
    public void ConfirmationStaysAboveScrollablePanes()
    {
        var shell = Source("UniHub.UI/MainWindow.cs");
        Assert.Contains("DisplayAreaFallback.Nearest).WorkArea", shell);
        Assert.DoesNotContain("AppWindow.Resize", shell);
        Assert.Contains("Grid.SetRow(scroll, 1)", shell);
        Assert.Matches(@"(?s)head.Children.Add\(Area\(.*?, Banners\)\)", shell);
        Assert.Contains("Maximum = 15", shell);
        Assert.Contains("Loc.KeepChanges.Text", shell);
        Assert.Contains("Loc.RevertNow.Text", shell);
        Assert.Contains("Rows(desktop)", shell);
        Assert.Contains("Rows(bench)", shell);
    }
}
