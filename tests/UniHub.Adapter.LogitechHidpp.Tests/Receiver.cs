using System.Text;

namespace UniHub.Adapter.LogitechHidpp.Tests;

// Independent wire-level peer. Unsupported calls fail the test, including any use of unknown features.
internal sealed class Receiver : IReports
{
    public ushort DeviceModel { get; init; }
    public bool HostMode { get; init; } = true;
    public byte Unit { get; set; } = 9;
    public byte Version { get; set; } = 1;
    public bool Swap { get; set; }
    public bool LongRequests { get; init; }
    public bool BadSet { get; init; }
    public bool NoSet { get; init; }
    public bool IgnoreWrites { get; set; }
    public bool LoseReadback { get; set; }
    public bool ChangedIndex { get; set; }
    public bool Block { get; set; }
    public bool Disposed { get; private set; }
    public bool HasPercent { get; init; } = true;
    public ushort Battery { get; init; } = 0x1004;
    public ushort Rate { get; init; } = 0x8061;
    public byte Mask { get; set; } = 127;
    public byte Interval { get; set; } = 3;
    public byte Sensors { get; init; } = 1;
    public int Dpi { get; set; } = 800;
    public const string Model = "HID++ wireless 鼠标";
    public readonly Dictionary<byte, byte> SlotErrors = [];
    public readonly List<byte[]> Requests = [];
    public readonly Queue<byte[]> Replies = [];
    public int Writes { get; private set; }
    public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool afterSet;

    public ValueTask SendAsync(byte[] raw, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Assert.False(Disposed);
        Assert.Equal(LongRequests ? 20 : 7, raw.Length);
        Assert.Equal(LongRequests ? 17 : 16, raw[0]);
        Assert.NotEqual(0, raw[3] & 15);
        Requests.Add(raw);
        if (Block) return ValueTask.CompletedTask;
        if (SlotErrors.TryGetValue(raw[1], out byte error))
        {
            Replies.Enqueue([16, raw[1], 0x8F, raw[2], raw[3], error, 0]);
            return ValueTask.CompletedTask;
        }
        if (afterSet && LoseReadback)
        {
            afterSet = false;
            throw new TimeoutException();
        }
        afterSet = false;
        ushort[] features = [0, Battery, 1, 5, 0x2201, Rate, 0xABCD];
        if (DeviceModel != 0) features = [.. features, 3, 0x8100];
        int function = raw[3] >> 4;
        var p = raw[4..];
        byte[] data;
        switch (raw[2], function)
        {
            case (0, 1): data = [4, 2, p[2]]; break;
            case (0, 0):
                int id = p[0] * 256 + p[1];
                int index = Array.IndexOf(features, (ushort)id);
                if (BadSet && id == 1) index = 0x8F;
                if (NoSet && id == 1) index = 0;
                if (ChangedIndex && id == 0x2201) index = 6;
                data = [(byte)Math.Max(index, 0), 0, 1];
                break;
            case (7, 0) when DeviceModel != 0:
                data = [2, 0, 0, 0, Unit, 0, (byte)(DeviceModel == 0xC08B ? 8 : 4),
                    (byte)(DeviceModel >> 8), (byte)DeviceModel, 0, 0, 0, 0];
                if (Swap) Unit++;
                break;
            case (7, 1) when DeviceModel != 0:
                data = [p[0], 82, 81, 77, Version, 0, 0, 0]; break;
            case (8, 2) when DeviceModel != 0: data = [(byte)(HostMode ? 2 : 1)]; break;
            case (2, 0): data = [(byte)(features.Length - 1)]; break;
            case (2, 1):
                int feature = features[p[0]];
                data = [(byte)(feature >> 8), (byte)feature, 0];
                break;
            case (3, 0): data = [(byte)Encoding.UTF8.GetByteCount(Model)]; break;
            case (3, 1): data = Encoding.UTF8.GetBytes(Model).Skip(p[0]).Take(16).ToArray(); break;
            case (1, 0) when Battery == 0x1004: data = [15, (byte)(HasPercent ? 3 : 1), 0]; break;
            case (1, 1) when Battery == 0x1004: data = [50, 4, 1, 0]; break;
            case (1, 0) when Battery == 0x1000: data = [80, 20, 0]; break;
            case (1, 0) when Battery == 0x1001: data = [16, 0, 128]; break;
            case (4, 0): data = [Sensors]; break;
            case (4, 1): data = [p[0], 0, 100, 0xE0, 50, 0x64, 0]; break;
            case (4, 2): data = [p[0], (byte)(Dpi >> 8), (byte)Dpi, 3, 32]; break;
            case (4, 3):
                Writes++;
                afterSet = true;
                if (!IgnoreWrites) Dpi = p[1] * 256 + p[2];
                data = [];
                break;
            case (5, 0) when Rate == 0x8060: data = [Mask]; break;
            case (5, 1) when Rate == 0x8061: data = [0, Mask]; break;
            case (5, 1) when Rate == 0x8060:
            case (5, 2) when Rate == 0x8061: data = [Interval]; break;
            case (5, 2) when Rate == 0x8060:
            case (5, 3) when Rate == 0x8061:
                Writes++;
                afterSet = true;
                if (!IgnoreWrites) Interval = p[0];
                data = [];
                break;
            default: throw new InvalidOperationException("Unexpected command " + Convert.ToHexString(raw));
        }
        byte[] response = new byte[data.Length > 3 || LongRequests ? 20 : 7];
        Array.Copy(raw, response, 4);
        response[0] = (byte)(response.Length == 20 ? 17 : 16);
        data.CopyTo(response, 4);
        Replies.Enqueue(response);
        return ValueTask.CompletedTask;
    }

    public async ValueTask<byte[]> ReceiveAsync(CancellationToken token)
    {
        if (Block)
        {
            Waiting.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
        return Replies.Dequeue();
    }

    public void Dispose() => Disposed = true;
}
