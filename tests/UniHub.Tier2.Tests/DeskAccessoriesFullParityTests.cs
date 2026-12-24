using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text.Json;
using UniHub.Adapter.LiveScreenGuard;
using UniHub.Host.Inventory;
using UniHub.Shared;

namespace UniHub.Tier2.Tests;

public sealed class DeskAccessoriesFullParityTests
{
    [Fact]
    public void CollectedDescriptorsMatchAllFiveInterfaces()
    {
        using var sample = JsonDocument.Parse(Samples.Load("LiveScreenGuard", "reference-hid.json"));
        var items = sample.RootElement.GetProperty("collections").EnumerateArray().ToArray();
        Assert.Equal(5, items.Length);
        var snapshot = DeskProbe.Snapshot(items.Select(it =>
        {
            var bytes = it.GetProperty("windowsPreparsedBase64").GetBytesFromBase64();
            var info = Convert.FromHexString(it.GetProperty("collectionInfoHex").GetString()!);
            Assert.Equal(BinaryPrimitives.ReadInt32LittleEndian(info), bytes.Length);
            Assert.True(bytes.AsSpan().StartsWith("HidP KDR"u8));
            ushort Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
            int Length(string name, int index)
            {
                var report = it.GetProperty(name);
                int start = Word(16 + index * 8), count = Word(18 + index * 8);
                var ids = Enumerable.Range(start, count).Select(i => bytes[44 + 104 * i + 2]).Distinct().Order();
                Assert.Equal(report.GetProperty("reportIds").EnumerateArray().Select(x => x.GetByte()), ids);
                Assert.Equal(Word(22 + index * 8), report.GetProperty("bytes").GetInt32());
                return Word(22 + index * 8);
            }
            return new DeskInterface(BinaryPrimitives.ReadUInt16LittleEndian(info.AsSpan(6)),
                BinaryPrimitives.ReadUInt16LittleEndian(info.AsSpan(8)), it.GetProperty("mi").GetInt32(),
                Word(10), Word(8), Length("input", 0), Length("output", 1), Length("feature", 2));
        }));
        Assert.All(snapshot, device => Assert.Equal(DeskStatus.Online, device.Status));
    }

    [Fact]
    public void ReadGateRejectsBootloaderEvenWithSpoofedCapsAndNeverAcceptsKeyboard()
    {
        var endpoint = new UniHub.Host.Inventory.Endpoint(0x2207, 0x0019, 0, 12, 1, 1025, 1025, 0);
        const string good = @"\\?\HID#VID_2207&PID_0019&MI_00#test";
        Assert.True(DeckReader.CanRead(good, endpoint));
        foreach (var id in new[] { "18D1&PID_D002", "0451&PID_ACE1", "3679&PID_0001" })
        {
            string path = $@"\\?\HID#VID_{id}&MI_00#test";
            Assert.False(WindowsHid.Candidate(path, out _, out _, out _));
            Assert.False(DeckReader.CanRead(path, endpoint));
            Assert.True(WindowsHid.Forbidden($@"USB\VID_{id}\test"));
        }
        Assert.False(DeckReader.CanRead(good, endpoint with { Vid = 0x18D1, Pid = 0xD002 }));
        Assert.False(DeckReader.CanRead(good.Replace("MI_00", "MI_01"), endpoint));
        Assert.False(DeckReader.CanRead(good, endpoint with { Usage = 6 }));
    }

    [Theory]
    [InlineData(0, DeckAction.DarkRoom)]
    [InlineData(1, DeckAction.SwitchScene)]
    [InlineData(2, DeckAction.SwitchDefaultAudio)]
    [InlineData(13, DeckAction.RestoreAutoCooling)]
    public void KeyEventsTriggerOnlyOnRisingEdgeAndCanBeRevoked(byte index, DeckAction action)
    {
        var map = new DeckMap();
        map.Bind(index, action);
        var report = new byte[1025];
        new byte[] { 0, 0x7c, 0x7c, 1, 1, 4, 0, 0, 0, 1, index, 1, 1 }.CopyTo(report, 0);
        Assert.True(DeckCodec.TryKey(report, out var down));
        Assert.Equal(new DeckKey(index, true), down);
        Assert.Equal(action, map.Resolve(down));
        Assert.Null(map.Resolve(down));
        report[12] = 0;
        Assert.True(DeckCodec.TryKey(report.AsSpan(1), out var up));
        Assert.Null(map.Resolve(up));
        Assert.Equal(action, map.Resolve(down));
        map.Revoke();
        Assert.Null(map.Resolve(down));
        Assert.Throws<ArgumentOutOfRangeException>(() => map.Bind(0, (DeckAction)999));
        Assert.False(DeckCodec.TryKey(report.AsSpan(1, 12), out _));
        foreach (int offset in new[] { 0, 1, 3, 4, 5, 9, 10, 11, 12, 200 })
        {
            byte old = report[offset];
            report[offset] = 255;
            Assert.False(DeckCodec.TryKey(report, out _));
            report[offset] = old;
        }
    }

    [Fact]
    public void DecimalBrightnessAndBcdResponseCannotBeConfusedWithKeys()
    {
        var request = DeckCodec.Brightness(86);
        Assert.Equal(1025, request.Length);
        Assert.Equal("007C7C000A020000003836", Convert.ToHexString(request.AsSpan(0, 11)));
        Assert.True(DeckCodec.Brightness(100).AsSpan(9, 3).SequenceEqual("100"u8));
        Assert.Equal((byte)'0', DeckCodec.Brightness(0)[9]);
        Assert.Throws<ArgumentOutOfRangeException>(() => DeckCodec.Brightness(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeckCodec.Brightness(101));
        byte[] reply = new byte[1024];
        Convert.FromHexString("7C7C030A0100000086").CopyTo(reply, 0);
        Assert.False(DeckCodec.TryKey(reply, out _));
        Assert.True(DeckCodec.TryBrightnessAck(reply, out int value));
        Assert.Equal(86, value);
        reply[8] = 0x8A;
        Assert.False(DeckCodec.TryBrightnessAck(reply, out _));
    }

    [Theory]
    [InlineData(7, 196, "2_1")]
    [InlineData(13, 402, "3_2")]
    public void SingleKeyZipRoundTripsRgbAcrossReportBoundaries(int key, int width, string slot)
    {
        var pixels = new byte[width * 196 * 3];
        new Random(42).NextBytes(pixels);
        var reports = DeckCodec.Icon(key, pixels);
        Assert.True(reports.Length > 1);
        Assert.All(reports, bytes => { Assert.Equal(1025, bytes.Length); Assert.Equal(0, bytes[0]); });
        var frame = reports.SelectMany(b => b.Skip(1)).ToArray();
        Assert.Equal("7C7C000D", Convert.ToHexString(frame.AsSpan(0, 4)));
        int size = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(4));
        Assert.False(frame.AsSpan(8 + size).ContainsAnyExcept((byte)0));
        using var zip = new ZipArchive(new MemoryStream(frame, 8, size));
        Assert.Equal(2, zip.Entries.Count);
        using var json = JsonDocument.Parse(zip.GetEntry("manifest.json")!.Open());
        var item = json.RootElement.GetProperty(slot);
        var path = item.GetProperty("ViewParam")[0].GetProperty("Icon").GetString()!;
        Assert.Matches("^Images/[0-9a-f]{40}\\.png$", path);
        using var icon = zip.GetEntry(path)!.Open();
        var png = new byte[zip.GetEntry(path)!.Length];
        icon.ReadExactly(png);
        Assert.Equal(width, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16)));
        Assert.Equal(196, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20)));
        int compressed = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(33));
        using var zlib = new ZLibStream(new MemoryStream(png, 41, compressed), CompressionMode.Decompress);
        byte[] row = new byte[width * 3];
        for (int y = 0; y < 196; y++)
        {
            Assert.Equal(0, zlib.ReadByte());
            zlib.ReadExactly(row);
            Assert.True(row.AsSpan().SequenceEqual(pixels.AsSpan(y * row.Length, row.Length)));
        }
        Assert.Throws<ArgumentException>(() => DeckCodec.Icon(key, pixels.AsSpan(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeckCodec.Icon(14, pixels));
    }

    // Tier2 has no WebOsTv project reference. Load the matching solution output only in tests.
    private static readonly Assembly Tv = LoadTv();

    private static Assembly LoadTv()
    {
        var project = new DirectoryInfo(AppContext.BaseDirectory);
        while (project.Name != "UniHub.Tier2.Tests") project = project.Parent!;
        var output = Path.GetRelativePath(project.FullName, AppContext.BaseDirectory);
        return Assembly.LoadFrom(Path.GetFullPath(Path.Combine(project.FullName, "../../src/adapters",
            "UniHub.Adapter.WebOsTv", output, "UniHub.Adapter.WebOsTv.dll")));
    }

    private static Type TvType(string name) => Tv.GetType("UniHub.Adapter.WebOsTv." + name, true)!;
    private static object CommandOf(string name) => Enum.Parse(TvType("Command"), name);

    private static dynamic Session(WebSocket client, string? mac = "02:11:22:33:44:55")
    {
        var settings = Activator.CreateInstance(TvType("Settings"), "192.168.8.20", 4001, "local-key", null, mac);
        Func<object, CancellationToken, Task<WebSocket>> connect = (_, _) => Task.FromResult(client);
        return Activator.CreateInstance(TvType("Driver"), BindingFlags.NonPublic | BindingFlags.Instance,
            null, [settings, connect], null)!;
    }

    [Fact]
    public async Task WakeUsesOnlyConfiguredMacAndNeverSendsWhilePaused()
    {
        using var socket = new ClientWebSocket();
        var send = TvType("Driver").GetMethod("SendWakeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var sent = new List<byte[]>();
        Func<byte[], CancellationToken, Task<int>> capture = (data, _) =>
        {
            sent.Add(data);
            return Task.FromResult(data.Length);
        };
        Task<bool> Wake(object driver) => (Task<bool>)send.Invoke(driver, [capture, CancellationToken.None])!;
        using dynamic driver = Session(socket);
        using dynamic noMac = Session(socket, null);
        Assert.False(await Wake(noMac));
        Assert.True(await Wake(driver));
        driver.Pause();
        Assert.False(await Wake(driver));
        Assert.Equal(new string('F', 12) + string.Concat(Enumerable.Repeat("021122334455", 16)),
            Convert.ToHexString(Assert.Single(sent)));
    }

    [Fact]
    public async Task LocalSsapExercisesPowerScreenAudioInputsLaunchAndToast()
    {
        await WithLocalTv(async (driver, peer) =>
        {
            Assert.False((bool)await driver.SetVolumeAsync(50));
            Assert.True((bool)await driver.PullAsync());
            Assert.Equal("com.webos.app.hdmi1", (string)driver.Current.ForegroundApp);
            var audio = await driver.GetVolumeAsync();
            Assert.Equal(30, (int)audio.Volume);
            Assert.False((bool)audio.Muted);
            Assert.True((bool)await driver.SetVolumeAsync(42));
            Assert.True((bool)await driver.SetVolumeAsync(42));
            Assert.True((bool)await driver.SetMuteAsync(true));
            Assert.True((bool)await driver.ToggleMuteAsync());
            var inputs = await driver.GetInputsAsync();
            Assert.Equal("Console", (string)inputs[0].Label);
            Assert.True((bool)await driver.SwitchInputAsync("HDMI_3"));
            Assert.Equal(3, (int)driver.Current.Hdmi);
            Assert.True((bool)await driver.LaunchAsync("netflix"));
            Assert.Equal("netflix", (string)driver.Current.ForegroundApp);
            Assert.True((bool)await driver.ToastAsync("暗室已就绪"));
            Assert.True((bool)await driver.ApplyAsync((dynamic)CommandOf("ScreenOff")));
            Assert.Equal("Screen Off", (string)driver.Current.Power);
            Assert.True((bool)await driver.ApplyAsync((dynamic)CommandOf("ScreenOn")));
            Assert.True((bool)await driver.ApplyAsync((dynamic)CommandOf("Standby")));
            Assert.Equal(Access.Read, (Access)driver.Access);
            Assert.Equal(new[] { "audio/setVolume", "audio/setMute", "audio/setMute", "tv/switchInput",
                "system.launcher/launch", "system.notifications/createToast", Power + "turnOffScreen",
                Power + "turnOnScreen", "system/turnOff" }, peer.Writes);
        });
    }

    [Fact]
    public async Task AcknowledgementWithoutVolumeChangeStopsWrites()
    {
        await WithLocalTv(async (driver, peer) =>
        {
            peer.IgnoreVolume = true;
            Assert.True((bool)await driver.PullAsync());
            Assert.False((bool)await driver.SetVolumeAsync(42));
            Assert.Equal(Health.Degraded, (Health)driver.Health);
            Assert.Contains("目标 音量 42，实际 音量 30", (string)driver.Notice);
            Assert.False((bool)await driver.SetMuteAsync(true));
            Assert.Single(peer.Writes);
        });
    }

    [Fact]
    public async Task InvalidOrUnlistedTargetsSendNoWrites()
    {
        await WithLocalTv(async (driver, peer) =>
        {
            Assert.True((bool)await driver.PullAsync());
            Assert.Throws<ArgumentOutOfRangeException>(() => { driver.SetVolumeAsync(101); });
            Assert.Throws<ArgumentException>(() => { driver.LaunchAsync("ssap://system/turnOff"); });
            Assert.Throws<ArgumentException>(() => { driver.ToastAsync("a\nb"); });
            Assert.False((bool)await driver.SwitchInputAsync("HDMI_2"));
            Assert.Empty(peer.Writes);
        });
    }

    private static async Task WithLocalTv(Func<dynamic, TestTv, Task> exercise)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, timeout.Token);
        using var server = await listener.AcceptTcpClientAsync(timeout.Token);
        listener.Stop();
        using var local = WebSocket.CreateFromStream(client.GetStream(), false, null, Timeout.InfiniteTimeSpan);
        using var remote = WebSocket.CreateFromStream(server.GetStream(), true, null, Timeout.InfiniteTimeSpan);
        using dynamic driver = Session(local);
        var peer = new TestTv();
        var serving = peer.ServeAsync(remote, timeout.Token);
        try { await exercise(driver, peer); }
        finally
        {
            await timeout.CancelAsync();
            try { await serving; }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
            catch (WebSocketException) when (local.State != WebSocketState.Open) { }
        }
    }

    private const string Power = "com.webos.service.tvpower/power/";

    private sealed class TestTv
    {
        public List<string> Writes { get; } = [];
        public bool IgnoreVolume;
        private string power = "Active", app = "com.webos.app.hdmi1";
        private int volume = 30;
        private bool mute;

        public async Task ServeAsync(WebSocket server, CancellationToken ct)
        {
            var buffer = new byte[4096];
            var ids = new HashSet<string>();
            while (true)
            {
                var frame = await server.ReceiveAsync(buffer.AsMemory(), ct);
                Assert.True(frame.EndOfMessage);
                Assert.Equal(WebSocketMessageType.Text, frame.MessageType);
                var request = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, frame.Count));
                var id = request.GetProperty("id").GetString()!;
                Assert.True(ids.Add(id));
                var payload = request.GetProperty("payload");
                bool register = request.GetProperty("type").GetString() == "register";
                object reply;
                if (register)
                {
                    Assert.Equal("local-key", payload.GetProperty("client-key").GetString());
                    var permissions = payload.GetProperty("manifest").GetProperty("permissions")
                        .EnumerateArray().Select(x => x.GetString()).ToArray();
                    Assert.Contains("CONTROL_AUDIO", permissions);
                    Assert.Contains("LAUNCH", permissions);
                    Assert.Contains("WRITE_NOTIFICATION_TOAST", permissions);
                    reply = new Dictionary<string, string> { ["client-key"] = "local-key" };
                }
                else
                {
                    string uri = request.GetProperty("uri").GetString()!;
                    Assert.StartsWith("ssap://", uri);
                    reply = Respond(uri[7..], payload);
                }
                await server.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    id, type = register ? "registered" : "response", payload = reply
                }).AsMemory(), WebSocketMessageType.Text, true, ct);
            }
        }

        private object Respond(string uri, JsonElement payload)
        {
            switch (uri)
            {
                case Power + "getPowerState": return new { returnValue = true, state = power };
                case "com.webos.applicationManager/getForegroundAppInfo": return new { returnValue = true, appId = app };
                case "audio/getVolume":
                    if (volume == 30) return new { returnValue = true, volume };
                    return new { returnValue = true, volumeStatus = new { volume, muteStatus = mute } };
                case "audio/getStatus": return new { returnValue = true, mute };
                case "tv/getExternalInputList": return new { returnValue = true,
                    devices = new[] { new { id = "HDMI_3", label = "Console", appId = "com.webos.app.hdmi3" } } };
                case "audio/setVolume":
                    Assert.Equal(42, payload.GetProperty("volume").GetInt32());
                    if (!IgnoreVolume) volume = 42;
                    break;
                case "audio/setMute": mute = payload.GetProperty("mute").GetBoolean(); break;
                case "tv/switchInput":
                    Assert.Equal("HDMI_3", payload.GetProperty("inputId").GetString());
                    app = "com.webos.app.hdmi3";
                    break;
                case "system.launcher/launch": app = payload.GetProperty("id").GetString()!; break;
                case "system.notifications/createToast":
                    Assert.Equal("暗室已就绪", payload.GetProperty("message").GetString());
                    break;
                case Power + "turnOffScreen": power = "Screen Off"; break;
                case Power + "turnOnScreen": power = "Active"; break;
                case "system/turnOff": power = "Active Standby"; break;
                default: throw new Xunit.Sdk.XunitException(uri);
            }
            Writes.Add(uri);
            return new { returnValue = true };
        }
    }
}
