using System.Collections.Immutable;
using static UniHub.Adapter.PointerHid.SynapseCodec;

namespace UniHub.Adapter.PointerHid;

internal sealed partial class ViperSession
{
    private byte[]? ReadData(byte[] request, bool receiver = false)
    {
        var reply = Exchange(request);
        if (!receiver && RazerHidCodec.Status(request, reply) == 4) TimedOut = true;
        if (RazerHidCodec.Status(request, reply) != 2) return null;
        // 05/81 has an 80-byte request and a variable-length response.
        if (request[7] == 5 && request[8] == 0x81)
        {
            if (reply[6] != 1 + reply[9]) return null;
        }
        else if (reply[6] != request[6]) return null;
        return reply[9..(9 + reply[6])];
    }

    internal bool? ReadLink()
    {
        var request = Link();
        var reply = Exchange(request);
        if (reply.Length == 0 || reply.AsSpan().IndexOfAnyExcept((byte)0) < 0 ||
            RazerHidCodec.Status(request, reply) is 0 or 4) return false;
        return ViperV4.Success(request, reply) && reply[9] <= 1 ? reply[9] == 1 : null;
    }

    internal Version? ReadReceiverFirmware()
    {
        var request = ReceiverFirmware();
        request[2] = 9; // Reference 00/93 receiver-local transaction.
        return Firmware(ReadData(request, true));
    }

    internal ReceiverStatus ReadReceiver()
    {
        var firmware = ReadReceiverFirmware();
        var serial = ReadData(ReceiverSerial(), true);
        bool? serialAvailable = serial is null ? null : serial.Any(b => b != 0);
        if (serial != null) Array.Clear(serial);
        bool? connected = ReadData(Link(), true) switch { [0] => false, [1] => true, _ => null };
        ConnectionQuality? quality = connected == true && ReadData(Quality(), true) is [>= 1 and <= 4] result
            ? (ConnectionQuality)result[0] : null;
        return new(firmware, serialAvailable, connected, quality, ReadIndicators());
    }

    internal OnboardProfiles? Inventory()
    {
        if (ReadData(MaxProfiles()) is not [> 0] max || TimedOut ||
            ReadData(ProfileCount()) is not [> 0] count || count[0] > max[0] ||
            ReadData(ProfileIds()) is not [_, ..] ids || ids[0] != count[0] ||
            ids.AsSpan(1).Contains((byte)0) || ids.Skip(1).Distinct().Count() != count[0]) return null;
        byte? active = count[0] == 1 ? ids[1] :
            ReadData(ActiveProfile()) is [var id] && ids.AsSpan(1).Contains(id) ? id : null;
        return new(max[0], [.. ids.Skip(1)], active);
    }

    internal MouseRotation? ReadRotation() => DecodeRotation(ReadData(Rotation()));
    internal Tracking? ReadTracking()
    {
        var state = ReadData(SensorState());
        if (state is null) return null;
        var mode = ReadData(LiftMode());
        return mode is null ? null : DecodeTracking(state, mode, ReadData(Cutoff()));
    }

    internal DynamicSensitivity? ReadSensitivity()
    {
        if (ReadData(Acceleration()) is not [1, <= 1] state || ReadData(Preset()) is not [1, <= 3] preset)
            return null;
        var mode = (SensitivityMode)preset[1];
        if (mode != SensitivityMode.Custom || state[1] == 0) return new(state[1] == 1, mode, []);
        var samples = new float[CurveLength];
        for (int offset = 0; offset < CurveLength; offset += 8)
            if (!ReadPage(offset, ReadData(CurvePage(offset)), samples)) return null;
        return new(true, mode, [.. samples]);
    }

    internal ButtonBinding? ReadButton(ButtonSlot slot) => ButtonCodec.Decode(slot, ReadData(ButtonCodec.Query(slot)));

    internal SynapseSettings ReadSettings()
    {
        var firmware = Firmware(ReadData(MouseFirmware()));
        var profiles = TimedOut ? null : Inventory();
        if (profiles is not { Maximum: 1, Active: 1 }) return new(firmware, profiles, null, null, null, ImmutableDictionary<ButtonSlot, ButtonBinding>.Empty);
        var rotation = ReadRotation();
        var tracking = TimedOut ? null : ReadTracking();
        var sensitivity = !TimedOut && firmware >= new Version(0, 0, 18, 8) ? ReadSensitivity() : null;
        var buttons = ImmutableDictionary.CreateBuilder<ButtonSlot, ButtonBinding>();
        foreach (var layer in Enum.GetValues<ButtonLayer>())
        foreach (var button in Enum.GetValues<ViperButton>())
        {
            if (TimedOut) break;
            var slot = new ButtonSlot(button, layer);
            if (ReadButton(slot) is { } binding) buttons.Add(slot, binding);
        }
        return new(firmware, profiles, rotation, tracking, sensitivity, buttons.ToImmutable());
    }

    // Verify each changed row separately. Never replay a SET after timeout, a stale ACK or mismatch.
    internal bool WriteRows(byte[][] rows)
    {
        foreach (var row in rows)
        {
            var query = (row[7], row[8]) switch
            {
                (11, 3) => SensorState(), (11, 11) => LiftMode(), (11, 5) => Cutoff(),
                (11, 16) => Acceleration(), (11, 17) => Preset(), (11, 19) => CurvePage(row[12]),
                (11, 20) => Rotation(),
                (2, 12) => ButtonCodec.Query(new((ViperButton)row[10], (ButtonLayer)row[11])),
                _ => throw new InvalidDataException()
            };
            var ack = Exchange(row);
            if (RazerHidCodec.Status(row, ack) == 4) TimedOut = true;
            if (row[7] == 11 && row[8] == 19) wait(15);
            var actual = ReadData(query);
            if (!ViperV4.Success(row, ack) || actual is null || !row.AsSpan(9, row[6]).SequenceEqual(actual))
                return false;
        }
        return true;
    }
}
