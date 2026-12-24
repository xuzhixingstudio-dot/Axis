namespace UniHub.Adapter.OpenRgbBridge;

// MSIMotherboard761Controller.cpp: setup_map and msi_mode_to_761_hw_mode.
// These are configuration slots. The HID report cannot identify attached LEDs.
public enum MsiZone { Jargb1, Jargb2, Jargb3, Jaf, Jpipe1, Jpipe2, Jpipe3, Jrgb1 = 9, SelectAll = 17 }
// 0x0A was read on MS-7E48. Preserve it on restore, never synthesize it as an effect.
public enum MsiMode : byte { Disabled, Rainbow, Static, Fire, Breathing, Ring, Lightning, Audio, Meteor, Direct, Factory10 = 0x0A }
public sealed record MsiLight(MsiZone Zone, MsiMode Mode, uint Rgb)
{
    public string ModeName => Mode switch
    {
        MsiMode.Disabled => "关闭", MsiMode.Rainbow => "彩虹", MsiMode.Static => "静态",
        MsiMode.Fire => "火焰", MsiMode.Breathing => "呼吸", MsiMode.Ring => "色环",
        MsiMode.Lightning => "闪电", MsiMode.Audio => "音乐律动", MsiMode.Meteor => "流星",
        MsiMode.Direct => "实时控制", MsiMode.Factory10 => "出厂模式 10",
        _ => throw new InvalidDataException("Unknown MSI mode.")
    };
}

internal static class MsiConfig
{
    private static int Offset(MsiZone zone) => 1 + 16 * (int)zone;

    internal static void Validate(ReadOnlySpan<byte> data)
    {
        // Index 289 is the save flag. Do not replay a persistent request.
        if (data.Length != 761 || data[0] != 0x50 || data[289..].IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException("Invalid MSI report or persistent save flag.");
        for (int i = 0; i < 18; i++)
        {
            var row = data.Slice(1 + i * 16, 16);
            if (!Enum.IsDefined((MsiZone)i))
            {
                if (row.IndexOfAnyExcept((byte)0) >= 0) throw new InvalidDataException("Unexpected MSI slot.");
            }
            else if (!Enum.IsDefined((MsiMode)row[0]) || row[13] > 3 || row.IndexOfAnyExcept((byte)0) < 0)
                throw new InvalidDataException("Unsupported or absent MSI slot.");
        }
    }

    internal static MsiLight[] Decode(byte[] data)
    {
        Validate(data);
        return Enum.GetValues<MsiZone>().Select(zone =>
        {
            int p = Offset(zone);
            uint rgb = (uint)(data[p + 1] << 16 | data[p + 2] << 8 | data[p + 3]);
            return new MsiLight(zone, (MsiMode)data[p], rgb);
        }).ToArray();
    }

    internal static byte[] Patch(byte[] snapshot, MsiZone? target, MsiMode mode, uint rgb)
    {
        Validate(snapshot);
        if (target is MsiZone zone && (!Enum.IsDefined(zone) || zone == MsiZone.SelectAll) ||
            mode is not (MsiMode.Static or MsiMode.Breathing or MsiMode.Rainbow) || rgb > 0xffffff)
            throw new ArgumentException("Invalid zone, mode or color.");
        byte[] result = [.. snapshot];
        foreach (var slot in Enum.GetValues<MsiZone>())
        {
            if (target != null && slot != target) continue;
            int p = Offset(slot);
            result[p] = (byte)mode;
            if (mode != MsiMode.Rainbow)
            {
                result[p + 1] = (byte)(rgb >> 16);
                result[p + 2] = (byte)(rgb >> 8);
                result[p + 3] = (byte)rgb;
            }
            result[p + 13] = 0; // one color
            // Preserve direction, speed, brightness, LED count and unused palette.
            // Detach an individually edited slot from Select All.
            int flags = result[p + 14] & (target == null ? 0xdf : 0x5f);
            result[p + 14] = (byte)(flags | (mode == MsiMode.Rainbow ? 0 : 0x20));
        }
        return result;
    }
}
