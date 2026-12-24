using UniHub.Adapter.LiveScreenGuard;
using UniHub.Shared;

namespace UniHub.Tier2.Tests;

public sealed class LiveScreenDeskTests
{
    private static readonly DeskInterface[] Reference =
    [
        new(0x2207, 0x0019, 0, 0x000C, 1, 1025, 1025, 0),
        new(0x1A2C, 0x151D, 1, 0xFF06, 1, 17, 1025, 0),
        new(0x0DB0, 0x84DF, -1, 0xFF0A, 0x000A, 64, 1024, 0),
        new(0x2207, 0x0019, 1, 1, 6, 9, 2, 0),
        new(0x1A2C, 0x151D, 0, 0xFF06, 1, 441, 441, 0)
    ];

    [Fact]
    public void IndependentCollectionsAreReadOnlyAndOnlyScreensCanPreview()
    {
        var devices = DeskProbe.Snapshot(Reference);
        Assert.Equal(["lx800", "dashboard-iii", "ulanzi"], devices.Select(d => d.Id));
        Assert.All(devices, d =>
        {
            Assert.Equal(Access.Read, d.Access);
            Assert.Equal(DeskStatus.Online, d.Status);
        });
        Assert.Equal([0, 1], devices[0].Interfaces.Select(e => e.Interface));
        Assert.Equal(15, devices[0].CreatePreview()!.MaxFps);
        Assert.Equal(2, devices[1].CreatePreview()!.MaxFps);
        Assert.Null(devices[2].CreatePreview());
        Assert.Throws<NotSupportedException>(() => new Driver(0x2207, 0x0019));
    }

    [Fact]
    public void IncompleteOrAmbiguousCollectionsRemainDiagnosticOnly()
    {
        var devices = DeskProbe.Snapshot([Reference[1], Reference[2] with { Page = 0xff00 }, Reference[0], Reference[3], Reference[3]]);
        Assert.All(devices, d =>
        {
            Assert.Equal(DeskStatus.Incomplete, d.Status);
            Assert.Null(d.CreatePreview());
        });
        var reconnected = DeskProbe.Snapshot([Reference[1], Reference[4], Reference[3] with { OutputBytes = 10 }, Reference[0]]);
        Assert.Equal([DeskStatus.Online, DeskStatus.Incomplete], reconnected.Select(d => d.Status));
    }

    [Fact]
    public void ForbiddenIdentitiesAndOtherProductsCannotContributeInterfaces()
    {
        var devices = DeskProbe.Snapshot([Reference[0] with { Vid = 0x18D1, Pid = 0xD002 },
            Reference[2] with { Pid = 0x0076 }, Reference[1] with { Vid = 0x0451, Pid = 0xACE1 }]);
        Assert.Empty(devices);
        Assert.Empty(DeskProbe.Snapshot([]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void SuspendBlacksTheBoundPreviewAndDropsQueuedPixels(int index)
    {
        var preview = DeskProbe.Snapshot(Reference)[index].CreatePreview()!;
        Assert.Equal(32 * 1024 * 1024, Codec.MaxBufferedBytes);
        Assert.True(preview.TryEnqueue(Command.LiveFrame, 1, 1, [1, 2, 3]));
        Assert.True(preview.TryRender(out _, out _));
        Assert.True(preview.TryEnqueue(Command.LiveFrame, 1, 1, [4, 5, 6]));
        preview.SetSession(false, false, suspended: true);
        Assert.Equal(new byte[3], preview.PreviewRgb24.ToArray());
        Assert.Equal(0, preview.BufferedBytes);
        Assert.Throws<NotSupportedException>(() => preview.TryEnqueue(Command.Flash, 1, 1, [1, 2, 3]));
        preview.SetSession(false, false);
        Assert.True(preview.PreviewRgb24.IsEmpty);
        Assert.False(preview.TryRender(out _, out _));
    }
}
