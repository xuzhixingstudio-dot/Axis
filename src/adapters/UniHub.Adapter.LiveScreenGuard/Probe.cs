namespace UniHub.Adapter.LiveScreenGuard;

public enum ScreenKind { Lx800, DynamicDashboardIII }

public static class Probe
{
    public static ScreenKind Identify(ushort vendor, ushort product) => (vendor, product) switch
    {
        (0x18D1, 0xD002) => throw new NotSupportedException("已拦截 Ulanzi Bootloader，禁止打开设备。"),
        (0x1A2C, 0x151D) => ScreenKind.Lx800,
        (0x0DB0, 0x84DF) => ScreenKind.DynamicDashboardIII,
        _ => throw new NotSupportedException("Unrecognized display.")
    };
}
