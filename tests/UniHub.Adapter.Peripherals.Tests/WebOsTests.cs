using System.Net.WebSockets;
using System.Text.Json;
using UniHub.Adapter.WebOsTv;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed class WebOsTests
{
    [Theory]
    [InlineData("192.168.1.33")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("10.0.0.1")]
    public void PrivateOnly(string ip) => Assert.Equal($"wss://{ip}:3001/", Probe.Endpoint(ip).AbsoluteUri);

    [Theory]
    [InlineData("172.32.0.1")]
    [InlineData("8.8.8.8")]
    [InlineData("192.168.0.255")]
    [InlineData("10.0.0.0")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.1.2")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("10.1")]
    [InlineData("010.0.0.1")]
    [InlineData("tv.local")]
    [InlineData("10.0.0.1@evil.example")]
    [InlineData("10.0.0.1:3000")]
    public void RejectsUnconfiguredDestinations(string ip) =>
        Assert.Throws<ArgumentException>(() => Probe.Endpoint(ip));

    [Fact]
    public void InvalidHdmiAndUnmatchedOrFailedRepliesAreRejected()
    {
        Assert.Throws<ArgumentException>(() => Codec.Request("q", Command.SwitchInput, 5));
        Assert.Throws<ArgumentException>(() => Codec.Request("q", Command.SwitchInput));
        Assert.Throws<ArgumentException>(() => Codec.Request("q", Command.Standby, 1));
        Assert.Throws<InvalidDataException>(() => Codec.Response(
            """{"id":"stale","type":"response","payload":{"returnValue":true}}"""u8, "q"));
        Assert.Throws<InvalidDataException>(() => Codec.Response(
            """{"id":"q","type":"response","payload":{"returnValue":false}}"""u8, "q"));
    }

    [Fact]
    public async Task ConfirmedPairingStoresClientKeyWithEndpointAndWakeAddress()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new WebOsConfigStore(root.FullName);
            var tv = new Tv();
            using var driver = new Driver(new Settings("192.168.1.2", 4443, mac: "02:11:22:33:44:55"),
                (_, _) => Task.FromResult<WebSocket>(tv));
            Assert.NotNull(await driver.PairAndSaveAsync(store));
            var saved = store.Read()!;
            Assert.Equal(tv.Key, saved.Key);
            Assert.Equal(4443, saved.Endpoint.Port);
            Assert.Equal("021122334455", saved.Mac);
            Assert.Single(root.GetFiles());
        }
        finally { root.Delete(true); }
    }

    private sealed class Tv : WebSocket
    {
        private readonly Queue<Queue<byte>> incoming = new();
        private bool closed;
        public override WebSocketState State => closed ? WebSocketState.Closed : WebSocketState.Open;
        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override string? SubProtocol => null;
        public override void Abort() => Dispose();
        public override void Dispose() => closed = true;
        public override Task CloseAsync(WebSocketCloseStatus status, string? reason, CancellationToken ct) =>
            throw new NotSupportedException();
        public override Task CloseOutputAsync(WebSocketCloseStatus status, string? reason, CancellationToken ct) =>
            throw new NotSupportedException();
        public string Power = "Active";
        public string App = "com.webos.app.hdmi1";
        public bool DisconnectOnWrite;
        public bool IgnoreScreenOff;
        public int Writes;
        public string Key { get; init; } = Guid.NewGuid().ToString("N");
        public Driver Session(bool paired = true) => new(new Settings("192.168.1.2", paired ? Key : null),
            (_, _) => Task.FromResult<WebSocket>(this));

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType type, bool end, CancellationToken ct)
        {
            Assert.Equal(WebSocketMessageType.Text, type);
            var req = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan());
            var id = req.GetProperty("id").GetString();
            var payload = req.GetProperty("payload");
            void Reply(string kind, object body)
            {
                incoming.Enqueue(new(JsonSerializer.SerializeToUtf8Bytes(new { id, type = kind, payload = body })));
            }
            if (req.GetProperty("type").GetString() == "register")
            {
                if (payload.TryGetProperty("client-key", out var key)) Assert.Equal(Key, key.GetString());
                else Reply("response", new { pairingType = "PROMPT" });
                Reply("registered", new Dictionary<string, string> { ["client-key"] = Key });
                return Task.CompletedTask;
            }
            const string power = "ssap://com.webos.service.tvpower/power/";
            switch (req.GetProperty("uri").GetString())
            {
                case power + "getPowerState":
                    Reply("response", new { returnValue = true, state = Power });
                    return Task.CompletedTask;
                case "ssap://com.webos.applicationManager/getForegroundAppInfo":
                    Reply("response", new { returnValue = true, appId = App });
                    return Task.CompletedTask;
                case power + "turnOffScreen":
                    Assert.Equal("active", payload.GetProperty("standbyMode").GetString());
                    if (!IgnoreScreenOff) Power = "Screen Off";
                    break;
                case power + "turnOnScreen": Power = "Active"; break;
                case "ssap://system/turnOff": Power = "Active Standby"; break;
                case "ssap://tv/switchInput":
                    Assert.Equal("HDMI_3", payload.GetProperty("inputId").GetString());
                    App = "com.webos.app.hdmi3";
                    break;
                default: throw new Xunit.Sdk.XunitException("Unexpected URI");
            }
            Writes++;
            if (!DisconnectOnWrite) Reply("response", new { returnValue = true });
            return Task.CompletedTask;
        }

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken ct)
        {
            if (incoming.Count == 0) throw new WebSocketException();
            var frame = incoming.Peek();
            int count = Math.Min(7, frame.Count);
            for (int i = 0; i < count; i++) buffer[i] = frame.Dequeue();
            if (frame.Count == 0) incoming.Dequeue();
            return Task.FromResult(new WebSocketReceiveResult(count, WebSocketMessageType.Text, frame.Count == 0));
        }
    }

    [Fact]
    public async Task PairingOnlyReturnsKeyAndReleases()
    {
        var tv = new Tv();
        using var driver = tv.Session(false);
        Assert.Equal(tv.Key, await driver.PairAsync());
        Assert.Equal(WebSocketState.Closed, tv.State);
        Assert.Equal(0, tv.Writes);
        Assert.Equal(Access.Read, driver.Access);
    }

    [Fact]
    public async Task PullScreenHdmiStandbyAndReadback()
    {
        var tv = new Tv();
        using var driver = tv.Session();
        Assert.False(await driver.ApplyAsync(Command.Standby));
        Assert.True(await driver.PullAsync());
        Assert.Equal(1, driver.Current!.Hdmi);
        Assert.True(await driver.ApplyAsync(Command.ScreenOff));
        Assert.Equal("Screen Off", driver.Current.Power);
        Assert.True(await driver.ApplyAsync(Command.ScreenOn));
        Assert.True(await driver.ApplyAsync(Command.SwitchInput, 3));
        Assert.Equal(3, driver.Current.Hdmi);
        Assert.True(await driver.ApplyAsync(Command.Standby));
        Assert.Equal(4, tv.Writes);
        Assert.Equal(Access.Read, driver.Access);
    }

    [Fact]
    public async Task PauseAndMaintenanceReleaseTheConnection()
    {
        var tv = new Tv();
        using var driver = tv.Session();
        Assert.True(await driver.PullAsync());
        driver.SetMaintenance(true);
        driver.Resume();
        Assert.Equal(WebSocketState.Closed, tv.State);
        Assert.False(await driver.PullAsync());
        Assert.False(await driver.ApplyAsync(Command.Standby));
        Assert.Equal(0, tv.Writes);
    }

    [Fact]
    public async Task SuccessfulAckWithStaleStateLocksEvenAfterPull()
    {
        var tv = new Tv { IgnoreScreenOff = true };
        using var driver = new Driver(new Settings("10.0.0.2", tv.Key), (_, _) =>
        {
            if (tv.State == WebSocketState.Closed) tv = new Tv { Key = tv.Key };
            return Task.FromResult<WebSocket>(tv);
        });
        Assert.True(await driver.PullAsync());
        Assert.False(await driver.ApplyAsync(Command.ScreenOff));
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.True(await driver.PullAsync());
        Assert.Equal(Access.Read, driver.Access);
        Assert.False(await driver.ApplyAsync(Command.Standby));
        Assert.Equal(0, tv.Writes);
    }

    [Fact]
    public async Task MissingKeyNeverStartsImplicitPairing()
    {
        int connections = 0;
        using var driver = new Driver(new Settings("10.0.0.2"), (_, _) =>
        {
            connections++;
            return Task.FromResult<WebSocket>(new Tv());
        });
        Assert.False(await driver.PullAsync());
        Assert.False(await driver.ApplyAsync(Command.ScreenOff));
        Assert.Equal(0, connections);
    }

    [Fact]
    public async Task DisconnectDoesNotProveStandby()
    {
        var tv = new Tv { DisconnectOnWrite = true };
        using var driver = tv.Session();
        Assert.True(await driver.PullAsync());
        Assert.False(await driver.ApplyAsync(Command.Standby));
        Assert.Equal(Health.Degraded, driver.Health);
        Assert.Equal(Access.Read, driver.Access);
        Assert.False(await driver.ApplyAsync(Command.ScreenOff));
    }
}
