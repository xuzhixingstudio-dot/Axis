using UniHub.Core;
using UniHub.Core.Protocols;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class AppearanceIntegrationTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("UniHub-appearance-");
    public void Dispose() => directory.Delete(true);

    private static string Packs([System.Runtime.CompilerServices.CallerFilePath] string source = "") =>
        Path.GetFullPath("../../protocols/packs", Path.GetDirectoryName(source)!);

    private DeviceAppearance Appearance() => new(new(Packs(), directory.FullName),
        new ColorwayStore(Path.Combine(directory.FullName, "state")),
        d => d.Id == "pointer" ? new(0x1532, 0x00E6, 3, 0x000C, 1, 91) : null);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChoiceIsLocalPersistentAndAvailableInReadOnlyMode(bool readOnly)
    {
        using (var rig = new LiveControlRig())
        using (var client = new UnifiedLiveHubClient(rig.Client, readOnly, appearance: Appearance()))
        {
            var mouse = (await client.PullAsync()).Devices["pointer"];
            Assert.Equal(("white", ColorwaySources.Pack), (mouse.Colorway, mouse.ColorwaySource));
            Assert.Null((await client.PullAsync()).Devices["gpu"].Colorway);
            Assert.Equal(Outcome.Invalid, (await client.ExecuteAsync(new SetColorway("pointer", "gold"))).Outcome);
            Assert.Equal(Outcome.NotFound, (await client.ExecuteAsync(new SetColorway("missing", "black"))).Outcome);
            var reply = await client.ExecuteAsync(new SetColorway("pointer", "black"));
            Assert.True(reply.Success);
            Assert.Equal(("black", ColorwaySources.User),
                (reply.State.Devices["pointer"].Colorway, reply.State.Devices["pointer"].ColorwaySource));
            Assert.Empty(rig.Calls);
        }
        using (var rig = new LiveControlRig())
        using (var client = new UnifiedLiveHubClient(rig.Client, readOnly, appearance: Appearance()))
        {
            Assert.Equal("black", (await client.PullAsync()).Devices["pointer"].Colorway);
            var automatic = await client.ExecuteAsync(new SetColorway("pointer", null));
            Assert.Equal(("white", ColorwaySources.Pack),
                (automatic.State.Devices["pointer"].Colorway, automatic.State.Devices["pointer"].ColorwaySource));
        }
    }

    [Fact]
    public async Task ClientWithoutAppearanceRefusesTheCommand()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        Assert.Null((await client.PullAsync()).Devices["pointer"].Colorway);
        Assert.Equal(Outcome.PolicyDisabled, (await client.ExecuteAsync(new SetColorway("pointer", "black"))).Outcome);
    }

    [Fact]
    public async Task FinishAndCommandSurviveTheWireFormat()
    {
        using var rig = new LiveControlRig();
        using var client = new UnifiedLiveHubClient(rig.Client, false, appearance: Appearance());
        var snapshot = await client.PullAsync();
        using var stream = new MemoryStream();
        await Frames.WriteAsync(stream, snapshot.Devices["pointer"]);
        await Frames.WriteAsync<HubCommand>(stream, new SetColorway("pointer", null));
        stream.Position = 0;
        var mouse = await Frames.ReadAsync<Device>(stream);
        Assert.Equal("white", mouse.Colorway);
        Assert.Equal(snapshot.Devices["pointer"].AvailableColorways.ToArray(), mouse.AvailableColorways.ToArray());
        Assert.Equal(new SetColorway("pointer", null), await Frames.ReadAsync<HubCommand>(stream));
    }
}
