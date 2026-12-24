using System.Diagnostics;
using System.Net;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Core.Updates;

public sealed class GitHubReleaseChecker : IUpdateChecker
{
    const string Endpoint = "https://api.github.com/repos/xuzhixingstudio-dot/Axis/releases/latest";
    const string Releases = "https://github.com/xuzhixingstudio-dot/Axis/releases";
    static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null
    }) { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 512 * 1024 };

    readonly HttpClient client;
    readonly Action<string> open;
    readonly string current;
    readonly object gate = new();
    Task<UpdateCheckStatus>? pending;
    long completed;
    public UpdateCheckStatus Status { get => Volatile.Read(ref field); private set => Volatile.Write(ref field, value); }
    public bool AutoCheckEnabled { get; private set; }
    public event EventHandler? Changed;

    public GitHubReleaseChecker(string version, bool autoCheck = false)
        : this(version, autoCheck, Client, url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { }

    internal GitHubReleaseChecker(string version, bool autoCheck, HttpClient client, Action<string> open)
    {
        this.client = client;
        this.open = open;
        current = version.Split('+')[0];
        Status = new(UpdateCheckState.Disabled, current, null, null, null, null);
        SetAutoCheck(autoCheck);
    }

    public void SetAutoCheck(bool enabled)
    {
        if (AutoCheckEnabled == enabled) return;
        AutoCheckEnabled = enabled;
        if (enabled) _ = CheckNowAsync(default);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task<UpdateCheckStatus> CheckNowAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<UpdateCheckStatus>(cancellationToken);
        lock (gate)
        {
            if (pending == null || pending.IsCompleted && Environment.TickCount64 - completed >= 2000)
            {
                Status = new(UpdateCheckState.Checking, current, null, null, null, null);
                pending = Task.Run(CheckAsync);
            }
            // A caller may stop waiting without cancelling another caller's shared request.
            return pending.WaitAsync(cancellationToken);
        }
    }

    async Task<UpdateCheckStatus> CheckAsync()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        UpdateCheckStatus result;
        try { result = await FetchAsync().ConfigureAwait(false); }
        catch (OperationCanceledException) { result = Result(UpdateCheckState.Failed, error: "timeout"); }
        catch (Exception e) when (e is HttpRequestException or IOException) { result = Result(UpdateCheckState.Failed, error: "network"); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { result = Result(UpdateCheckState.Failed, error: "response"); }
        Status = result;
        completed = Environment.TickCount64;
        Changed?.Invoke(this, EventArgs.Empty);
        return result;
    }

    UpdateCheckStatus Result(UpdateCheckState state, string? latest = null, string? url = null, string? error = null) =>
        new(state, current, latest, url, DateTimeOffset.UtcNow, error);

    async Task<UpdateCheckStatus> FetchAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.UserAgent.ParseAdd("Axis/1.0");
        using var response = await client.SendAsync(request).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return Result(UpdateCheckState.UpToDate);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            return Result(UpdateCheckState.Failed, error: "limit");
        if (response.StatusCode != HttpStatusCode.OK) return Result(UpdateCheckState.Failed, error: "http");

        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false));
        var release = json.RootElement;
        if (release.ValueKind != JsonValueKind.Object) throw new JsonException();
        if (release.TryGetProperty("draft", out var draft))
        {
            if (draft.ValueKind == JsonValueKind.True) return Result(UpdateCheckState.UpToDate);
            if (draft.ValueKind != JsonValueKind.False) throw new JsonException();
        }
        if (!release.TryGetProperty("tag_name", out var name) || name.ValueKind != JsonValueKind.String ||
            name.GetString() is not string tag || UpdateVersion.Parse(tag) is not { } latest ||
            UpdateVersion.Parse(current) is not { } installed) throw new JsonException();
        if (latest.CompareTo(installed) <= 0) return Result(UpdateCheckState.UpToDate, tag);

        // Only accept the exact page for the validated SemVer tag. Never pass arbitrary API links to the shell.
        var page = Releases + "/tag/" + tag;
        var exact = release.TryGetProperty("html_url", out var link) && link.ValueKind == JsonValueKind.String &&
            link.GetString() == page;
        return Result(UpdateCheckState.UpdateAvailable, tag, exact ? page : Releases);
    }

    public void OpenReleasesPage()
    {
        if (Status is not { State: UpdateCheckState.UpdateAvailable, ReleaseUrl: { } url }) return;
        try { open(url); }
        catch (System.ComponentModel.Win32Exception) { }
        catch (InvalidOperationException) { }
    }
}
