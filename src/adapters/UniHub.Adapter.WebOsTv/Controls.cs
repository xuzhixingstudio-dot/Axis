using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using UniHub.Shared;

namespace UniHub.Adapter.WebOsTv;

public sealed record AudioState(int Volume, bool Muted);
public sealed record ExternalInput(string Id, string Label, string? AppId);

public sealed partial class Driver
{
    // Extended reads are opt-in. Keep the host's periodic power pull small.
    public Task<AudioState?> GetVolumeAsync(CancellationToken token = default) =>
        QueryConnectedAsync(ReadAudioAsync, token);

    public Task<IReadOnlyList<ExternalInput>?> GetInputsAsync(CancellationToken token = default) =>
        QueryConnectedAsync(ReadInputsAsync, token);

    private async Task<T?> QueryConnectedAsync<T>(Func<CancellationToken, Task<T>> query,
        CancellationToken token) where T : class
    {
        T? result = null;
        return await RunAsync(async ct =>
        {
            if (Current is not { Awake: true }) throw new InvalidOperationException();
            result = await query(ct);
        }, false, token) ? result : null;
    }

    private async Task<AudioState> ReadAudioAsync(CancellationToken ct)
    {
        var response = await QueryAsync(Command.Volume, ct);
        var status = response.TryGetProperty("volumeStatus", out var nested) ? nested : response;
        if (!status.TryGetProperty("volume", out var value) || !value.TryGetInt32(out int volume)
            || volume is < 0 or > 100) throw new InvalidDataException();
        if (!status.TryGetProperty("muteStatus", out var mute) && !status.TryGetProperty("mute", out mute) &&
            !response.TryGetProperty("muted", out mute) &&
            !(await QueryAsync(Command.AudioStatus, ct)).TryGetProperty("mute", out mute))
            throw new InvalidDataException();
        return new(volume, mute.GetBoolean());
    }

    private async Task<IReadOnlyList<ExternalInput>> ReadInputsAsync(CancellationToken ct)
    {
        var response = await QueryAsync(Command.ExternalInputs, ct);
        if (!response.TryGetProperty("devices", out var devices)) throw new InvalidDataException();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var inputs = new List<ExternalInput>();
        foreach (var device in devices.EnumerateArray())
        {
            var id = Codec.Field(device, "id");
            if (!ids.Add(id) || !Identifier(id)) throw new InvalidDataException();
            var label = device.TryGetProperty("label", out var name) && name.ValueKind == JsonValueKind.String
                && name.GetString() is { Length: > 0 } text ? text : id;
            string? app = device.TryGetProperty("appId", out var appId) && appId.ValueKind == JsonValueKind.String
                ? appId.GetString() : null;
            if (string.IsNullOrEmpty(app) && id is "HDMI_1" or "HDMI_2" or "HDMI_3" or "HDMI_4")
                app = $"com.webos.app.hdmi{id[^1]}";
            inputs.Add(new(id, label, app));
        }
        return inputs.AsReadOnly();
    }

    public Task<bool> SetVolumeAsync(int volume, CancellationToken token = default)
    {
        if (volume is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(volume));
        return ChangeAudioAsync(volume, null, token);
    }

    public Task<bool> SetMuteAsync(bool mute, CancellationToken token = default) =>
        ChangeAudioAsync(null, mute, token);

    public Task<bool> ToggleMuteAsync(CancellationToken token = default) =>
        ChangeAudioAsync(null, null, token);

    private Task<bool> ChangeAudioAsync(int? volume, bool? mute, CancellationToken token) =>
        RunAsync(async ct =>
        {
            if (!(await ReadAsync(ct)).Awake) throw new InvalidOperationException();
            var before = await ReadAudioAsync(ct);
            bool targetMute = mute ?? !before.Muted;
            bool Matches(AudioState s) => volume != null ? s.Volume == volume : s.Muted == targetMute;
            if (Matches(before)) return;
            var id = NextId();
            var request = volume is int v ? Codec.Volume(id, v) : Codec.Mute(id, targetMute);
            string expected = volume != null ? $"音量 {volume}" : $"静音 {targetMute}";
            await WriteCheckedAsync(id, request, expected, async () =>
            {
                var after = await ReadAudioAsync(ct);
                if (Matches(after)) return null;
                return volume != null ? $"音量 {after.Volume}" : $"静音 {after.Muted}";
            }, ct);
        }, true, token);

    private static bool Identifier(string value) => value is { Length: > 0 and <= 256 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    public Task<bool> SwitchInputAsync(string inputId, CancellationToken token = default) =>
        SelectAsync(inputId, true, token);

    public Task<bool> LaunchAsync(string appId, CancellationToken token = default) =>
        SelectAsync(appId, false, token);

    private Task<bool> SelectAsync(string target, bool input, CancellationToken token)
    {
        if (!Identifier(target)) throw new ArgumentException("无效的输入源或应用标识", nameof(target));
        return RunAsync(async ct =>
        {
            var before = await ReadAsync(ct);
            if (before.Power != "Active") throw new InvalidOperationException();
            var app = input ? (await ReadInputsAsync(ct)).SingleOrDefault(d => d.Id == target)?.AppId : target;
            if (string.IsNullOrEmpty(app) || !Identifier(app)) throw new InvalidDataException();
            if (app == before.ForegroundApp) return;
            var id = NextId();
            await WriteCheckedAsync(id, input ? Codec.Switch(id, target) : Codec.Launch(id, target), app, async () =>
            {
                var foreground = (await ReadAsync(ct)).ForegroundApp;
                return foreground == app ? null : foreground ?? "未知";
            }, ct);
        }, true, token);
    }

    // A toast has no persistent state. Only the SSAP acknowledgement can be reported.
    public Task<bool> ToastAsync(string message, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 256 || message.Any(char.IsControl))
            throw new ArgumentException("通知须为 1–256 字符单行文本", nameof(message));
        return RunAsync(async ct =>
        {
            if ((await ReadAsync(ct)).Power != "Active") throw new InvalidOperationException();
            var id = NextId();
            await SendAsync(Codec.Toast(id, message), ct);
            await ReceiveAsync(id, ct);
        }, true, token);
    }

    // Explicit user action only. Success means one datagram sent; confirm power via a later PullAsync.
    public Task<bool> SendWakeAsync(CancellationToken token = default) =>
        SendWakeAsync(async (packet, ct) =>
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
            return await udp.SendAsync(packet, new IPEndPoint(IPAddress.Broadcast, 9), ct);
        }, token);

    internal Task<bool> SendWakeAsync(Func<byte[], CancellationToken, Task<int>> send, CancellationToken token)
    {
        if (!settings.Paired || settings.Mac == null) return Task.FromResult(false);
        return RunAsync(async ct =>
        {
            if (Health == Health.Degraded) throw new InvalidOperationException();
            var mac = Convert.FromHexString(settings.Mac);
            var packet = new byte[102];
            packet.AsSpan(0, 6).Fill(0xFF);
            for (int offset = 6; offset < packet.Length; offset += 6) mac.CopyTo(packet, offset);
            ct.ThrowIfCancellationRequested();
            if (await send(packet, ct) != packet.Length) throw new IOException();
        }, false, token);
    }
}
