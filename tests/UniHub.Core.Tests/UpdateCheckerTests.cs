using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using UniHub.Core.Updates;
using UniHub.UI;

namespace UniHub.Core.Tests;

public sealed class UpdateCheckerTests
{
    const string Releases = "https://github.com/xuzhixingstudio-dot/Axis/releases";
    sealed class Stub : HttpMessageHandler
    {
        public int Calls;
        public string? Opened;
        public Func<Task<HttpResponseMessage>> Reply = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("https://api.github.com/repos/xuzhixingstudio-dot/Axis/releases/latest", request.RequestUri?.AbsoluteUri);
            Assert.Null(request.Content);
            Assert.Equal("Axis/1.0", request.Headers.UserAgent.ToString());
            Assert.Single(request.Headers);
            return Reply();
        }

        public GitHubReleaseChecker Create(string version = "0.1.0", bool auto = false) =>
            new(version, auto, new HttpClient(this), url => Opened = url);
    }

    static Stub Json(string json) => new()
    {
        Reply = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) })
    };
    static Stub Release(string version, string? url = null) =>
        Json(JsonSerializer.Serialize(new { tag_name = version, html_url = url, draft = false }));

    [Fact]
    public void DisabledAtStartup()
    {
        var stub = new Stub();
        var checker = stub.Create(auto: new UiSettings().AutoCheckUpdates);
        checker.SetAutoCheck(false);
        checker.OpenReleasesPage();
        Assert.Null(stub.Opened);
        Assert.False(checker.AutoCheckEnabled);
        Assert.Equal(UpdateCheckState.Disabled, checker.Status.State);
        Assert.Equal(0, stub.Calls);
    }

    [Fact]
    public async Task ManualIsOnePrivateGetWithoutConsent()
    {
        var stub = new Stub();
        var checker = stub.Create("0.1.0+local.build");
        var status = await checker.CheckNowAsync(default);
        Assert.Equal(1, stub.Calls);
        Assert.Equal("0.1.0", status.CurrentVersion);
        Assert.Equal(UpdateCheckState.UpToDate, status.State);
        Assert.Null(status.LatestVersion);
        Assert.Null(status.ErrorCode);
        Assert.NotNull(status.CheckedAtUtc);
        Assert.False(checker.AutoCheckEnabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OptInChecksOnce(bool persisted)
    {
        var stub = new Stub();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        stub.Reply = () => { started.TrySetResult(); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)); };
        var checker = stub.Create(auto: persisted);
        if (!persisted) checker.SetAutoCheck(true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        checker.SetAutoCheck(true);
        Assert.True(checker.AutoCheckEnabled);
        await checker.CheckNowAsync(default);
        checker.SetAutoCheck(false);
        Assert.False(checker.AutoCheckEnabled);
        Assert.Equal(1, stub.Calls);
    }

    [Theory]
    [InlineData("0.1.0-preview", "v0.1.0", true)]
    [InlineData("0.1.0+local.build", "v0.1.0", false)]
    [InlineData("0.1.0", "v0.1.0-preview", false)]
    [InlineData("0.1.0", "0.1.1", true)]
    [InlineData("0.1.0", "0.2.0-beta.1", true)]
    [InlineData("0.1.0", "0.1.0+build.02", false)]
    [InlineData("0.1.0-beta.2", "0.1.0-beta.10", true)]
    [InlineData("0.1.0-beta.2", "0.1.0-beta", false)]
    [InlineData("0.1.0-1", "0.1.0-alpha", true)]
    [InlineData("0.1.0-Alpha", "0.1.0-alpha", true)]
    [InlineData("1.2.3-rc.1", "1.2.3-rc.1+build", false)]
    [InlineData("1.2.3", "0.99.99", false)]
    [InlineData("1.2.3", "999999999999999999999999.0.0", true)]
    public async Task Precedence(string current, string tag, bool newer)
    {
        var result = await Release(tag).Create(current).CheckNowAsync(default);
        Assert.Equal(newer ? UpdateCheckState.UpdateAvailable : UpdateCheckState.UpToDate, result.State);
        Assert.Equal(tag, result.LatestVersion);
        Assert.Equal(newer, result.ReleaseUrl != null);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.0.0-01")]
    [InlineData("1.0.0-x..b")]
    [InlineData("01.0.0")]
    [InlineData("1.0.0+")]
    [InlineData("1.0.0/../../x")]
    [InlineData("1.0.0\n")]
    [InlineData("1.0.0-预览")]
    public async Task RejectInvalidVersion(string tag) =>
        Assert.Equal(UpdateCheckState.Failed, (await Release(tag).Create().CheckNowAsync(default)).State);

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"tag_name\":\"\\uD800\"}")]
    [InlineData("{\"tag_name\":true}")]
    [InlineData("{\"tag_name\":\"1.0.0\",\"draft\":\"false\"}")]
    public async Task BadPayload(string json) =>
        Assert.Equal("response", (await Json(json).Create().CheckNowAsync(default)).ErrorCode);

    [Fact]
    public async Task IgnoreDraft()
    {
        var result = await Json("{\"draft\":true,\"tag_name\":\"v2.0.0\"}").Create().CheckNowAsync(default);
        Assert.Equal(UpdateCheckState.UpToDate, result.State);
        Assert.Null(result.ReleaseUrl);
    }

    [Theory]
    [InlineData(403, "limit")]
    [InlineData(429, "limit")]
    [InlineData(302, "http")]
    [InlineData(500, "http")]
    [InlineData(0, "network")]
    [InlineData(-1, "timeout")]
    [InlineData(-2, "network")]
    public async Task QuietFailure(int code, string error)
    {
        var stub = new Stub { Reply = () => code switch
        {
            0 => throw new HttpRequestException(),
            -1 => throw new TaskCanceledException(),
            -2 => throw new IOException(),
            _ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)code))
        } };
        var checker = stub.Create();
        var result = await checker.CheckNowAsync(default);
        checker.OpenReleasesPage();
        Assert.Null(stub.Opened);
        Assert.Equal(UpdateCheckState.Failed, result.State);
        Assert.Equal(error, result.ErrorCode);
        Assert.Equal(1, stub.Calls);
    }

    [Theory]
    [InlineData("https://github.com.evil.test{path}")]
    [InlineData("https://github.com@evil.test{path}")]
    [InlineData("http://github.com{path}")]
    [InlineData(Releases + "/tag/../download/file.exe")]
    [InlineData(Releases + "/tag/%2F%2Fevil.test")]
    [InlineData(Releases + "/tag/v1.0.0?redirect=evil")]
    [InlineData(Releases + ".evil")]
    [InlineData("file:///tmp/example")]
    [InlineData(Releases + "/tag/v1.0.0")]
    public async Task OnlyOpenOfficialPageOnClick(string url)
    {
        url = url.Replace("{path}", new Uri(Releases).AbsolutePath);
        var stub = Release("v1.0.0", url);
        var checker = stub.Create();
        var result = await checker.CheckNowAsync(default);
        Assert.Null(stub.Opened);
        checker.OpenReleasesPage();
        Assert.Equal(url == Releases + "/tag/v1.0.0" ? url : Releases, stub.Opened);
        Assert.Equal(result.ReleaseUrl, stub.Opened);
        Assert.Equal(1, stub.Calls);
    }

    [Fact]
    public async Task ConcurrentAndRapidChecksCoalesce()
    {
        var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new Stub { Reply = () => reply.Task };
        var checker = stub.Create();
        var states = new List<UpdateCheckState>();
        checker.Changed += (_, _) => states.Add(checker.Status.State);
        var calls = Enumerable.Range(0, 30).Select(_ => checker.CheckNowAsync(default)).ToArray();
        using var stop = new CancellationTokenSource();
        var waiter = checker.CheckNowAsync(stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
        reply.SetResult(new(HttpStatusCode.NotFound));
        await Task.WhenAll(calls);
        await checker.CheckNowAsync(default);
        Assert.Equal(1, stub.Calls);
        Assert.Equal([UpdateCheckState.Checking, UpdateCheckState.UpToDate], states);
    }

    [Fact]
    public void MenuAndStripUsePaletteAndPairedLabels()
    {
        static string Source(string file, [CallerFilePath] string path = "") => File.ReadAllText(
            Path.Combine(Path.GetDirectoryName(path)!, "../../src/UniHub.UI", file));
        var ui = Source("MainWindow.Updates.cs");
        Assert.DoesNotMatch(@"#[\da-fA-F]{3,8}|FromArgb|SolidColorBrush|Colors\.", ui);
        Assert.Contains("CardFill", ui);
        Assert.Contains("SwitchRow(Loc.AxisAutoCheck.Text", ui);
        // The English default-off qualifier must stay visible at large text scales.
        var kit = Source("ConsoleKit.cs");
        var row = kit[kit.IndexOf("SwitchRow(string title, string? note, Element control)", StringComparison.Ordinal)..];
        Assert.Contains("label.TextWrapping = TextWrapping.Wrap", row[..row.IndexOf('}')]);
        Assert.Contains("label.TextTrimming = TextTrimming.None", row[..row.IndexOf('}')]);
        Assert.Contains("Loc.AxisCheck.Text", ui);
        Assert.Equal("自动检查更新（默认关闭）", Loc.AxisAutoCheck.Zh);
        Assert.Equal("立即检查更新", Loc.AxisCheck.Zh);
        foreach (var label in new[] { Loc.AxisAutoCheck, Loc.AxisCheck, Loc.AxisAvailable, Loc.AxisDownload, Loc.AxisDismiss })
        {
            Assert.Matches(@"[\u3400-\u9fff]", label.Zh);
            Assert.Matches("[a-zA-Z]", label.En);
        }
    }
}
