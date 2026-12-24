using System.Buffers.Binary;
using UniHub.Shared;

namespace UniHub.Adapter.HeadsetHid;

public sealed record AmbientSettings(AncMode Mode, int Level, bool VoiceFocus);

public sealed record H9Status(bool Connected, Battery? Battery = null, Anc? Anc = null,
    int? Sidetone = null, int? GameChatRaw = null)
{
    public bool? SidetoneEnabled => Sidetone.HasValue ? Sidetone > 0 : null;
    public int? AutoPowerOffMinutes { get; init; }

    // No verified H9 II MI_05 commands. Never substitute local profiles for device readings.
    public Eq? TenBandEqPreset => null;
    public bool? SpatialAudioEnabled => null;
}

// Only the control collection is opened. GET replies and SET notifications never
// substitute for one another, even when the payload matches.
internal sealed class H9Session(Stream stream) : IVerifiedSession
{
    private ushort counter = (ushort)Random.Shared.Next(2, 65535);

    internal bool ProbeUnanswered { get; private set; }

    private sealed class SilentProbe : IOException;

    private byte[] Exchange(byte id, Func<ushort, byte[]>? encode = null, bool probe = false)
    {
        ushort tid = counter = counter == ushort.MaxValue ? (ushort)2 : (ushort)(counter + 1);
        byte[] request = encode == null ? Codec.Get(id, tid) : encode(tid);
        using var timeout = new CancellationTokenSource(probe ? 250 : 1500);
        bool received = false;
        try
        {
            stream.WriteAsync(request, timeout.Token).AsTask().GetAwaiter().GetResult();
            var frame = new byte[Codec.Length];
            for (int i = 0; i < 16; i++)
            {
                int count = stream.ReadAsync(frame, timeout.Token).AsTask().GetAwaiter().GetResult();
                received |= count > 0;
                if (count != frame.Length) throw new IOException("Short H9 II report.");
                if (frame[2] == 4 && frame[9] == id && frame[10] == (encode == null ? 0x10 : 0x20) &&
                    BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(11)) == tid && Codec.ValidFrame(frame))
                    return frame;
            }
        }
        catch (IOException) when (probe && !received) { throw new SilentProbe(); }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            if (probe) throw new SilentProbe();
        }
        throw new IOException($"H9 II 0x{id:X2} timed out.");
    }

    private bool Linked() => Codec.DecodeLink(Exchange(1));

    private byte[] Ambient()
    {
        var frame = Exchange(0x41);
        if (frame[1] != 16) throw new InvalidDataException("Missing ambient settings.");
        Codec.DecodeAnc(frame);
        return frame;
    }

    private int Sidetone() => Codec.DecodeSidetone(Exchange(0x23));
    private int Balance() => Codec.DecodeBalance(Exchange(0x22));
    private int Timer() => Codec.DecodeAutoPowerOff(Exchange(8));

    internal AmbientSettings? Settings { get; private set; }

    public Anc Read()
    {
        var frame = Ambient();
        Settings = DecodeSettings(frame);
        return new(Settings.Mode);
    }

    private static AmbientSettings DecodeSettings(byte[] frame) =>
        new(Codec.DecodeAnc(frame), frame[14], frame[16] == 1);

    private static T? Optional<T>(Func<T?> query)
    {
        try { return query(); }
        catch (Exception e) when (e is IOException or InvalidDataException) { return default; }
    }

    internal H9Status Pull(bool includeTimer)
    {
        Settings = null;
        ProbeUnanswered = false;
        Battery? battery;
        try
        {
            if (!Codec.DecodeLink(Exchange(1, probe: true))) return new(false);
            try { battery = Codec.DecodeBattery(Exchange(4, probe: true)); }
            catch (Exception e) when (e is InvalidDataException || e is IOException and not SilentProbe)
            { battery = null; }
        }
        catch (IOException)
        {
            ProbeUnanswered = true;
            return new(false);
        }
        var anc = Optional(Read);
        var tone = Optional<int?>(() => Sidetone());
        var mix = Optional<int?>(() => Balance());
        return new(true, battery, anc, tone, mix)
        {
            AutoPowerOffMinutes = includeTimer ? Optional<int?>(() => Timer()) : null
        };
    }

    private byte[]? expectedAmbient;

    public void Write(SetAnc change) => WriteAmbient(change.Mode, null, null);

    internal AmbientSettings WriteAmbient(AncMode? mode, int? level, bool? voiceFocus)
    {
        if (!Linked()) throw new IOException("Headset disconnected.");
        var frame = Ambient();
        var data = frame[13..17];
        if (mode.HasValue) data[0] = Codec.ModeByte(mode.Value);
        if (level.HasValue) data[1] = checked((byte)level.Value);
        if (voiceFocus.HasValue) data[3] = (byte)(voiceFocus.Value ? 1 : 0);
        Exchange(0x41, tid => Codec.Set(0x41, tid, data));
        expectedAmbient = data;
        return new(mode ?? Codec.DecodeAnc(frame), data[1], data[3] == 1);
    }

    internal (Anc Actual, bool Matches) VerifyAnc()
    {
        // The headset applies ANC asynchronously. Poll GET only, never repeat SET.
        for (int attempt = 0; ; attempt++)
        {
            Thread.Sleep(75);
            var frame = Ambient();
            Settings = DecodeSettings(frame);
            bool matches = frame.AsSpan(13, 4).SequenceEqual(expectedAmbient);
            if (matches || attempt == 3) return (new(Codec.DecodeAnc(frame)), matches);
        }
    }

    internal int WriteSidetone(int level) =>
        SetAndRead(0x23, level, Sidetone, Codec.EncodeSidetone);

    internal int WriteBalance(int balance) =>
        SetAndRead(0x22, balance, Balance, Codec.EncodeBalance);

    internal int WriteTimer(int minutes) =>
        SetAndRead(0x81, minutes, Timer, Codec.EncodeAutoPowerOff);

    private int SetAndRead(byte id, int value, Func<int> read, Func<int, ushort, byte[]> encode)
    {
        if (!Linked()) throw new IOException("Headset disconnected.");
        int previous = read();
        if (previous == value) return value;
        Exchange(id, tid => encode(value, tid));
        // Reference can acknowledge a new mix or timer while GET still returns the old value.
        // Only wait out a stale baseline. Never repeat SET or mask a third-party change.
        for (int attempt = 0; ; attempt++)
        {
            int actual = read();
            if (actual != previous || attempt == 4 || id is not (0x22 or 0x81)) return actual;
            Thread.Sleep(75);
        }
    }

    public void Dispose() => stream.Dispose();
}
