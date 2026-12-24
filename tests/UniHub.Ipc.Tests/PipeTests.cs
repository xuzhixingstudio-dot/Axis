using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using UniHub.Ipc;
using UniHub.MockSandbox;
using UniHub.Shared;

namespace UniHub.Ipc.Tests;

public sealed class PipeTests : IAsyncLifetime
{
    private readonly string ui = "UniHub.Tests.UI." + Guid.NewGuid();
    private readonly string agent = "UniHub.Tests.Agent." + Guid.NewGuid();
    private readonly MockHubClient mock = new();
    private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
    private CancellationToken Token => timeout.Token;
    private NamedPipeHubServer server = null!;
    private Task running = null!;

    public Task InitializeAsync()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        server = new(mock, identity, process.SessionId, Environment.ProcessPath!, Environment.ProcessPath!,
            (report, _) => ValueTask.FromResult(new AgentResponse(report.Kind == SessionEventKind.Poll ? "app" : null)),
            ui, agent);
        running = server.RunAsync(Token);
        return running.IsCompleted ? running : Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        server.Revoke();
        await running.WaitAsync(TimeSpan.FromSeconds(5));
        server.Dispose();
        timeout.Dispose();
        mock.Dispose();
    }

    [Fact]
    public async Task LogonSidGetsDataAccessButCannotCreateServerInstances()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = LocalPipe.LogonSid(identity);
        using var pipe = LocalPipe.Client(ui);
        await pipe.ConnectAsync(Token);
        var acl = pipe.GetAccessControl();
        Assert.Equal(identity.User, acl.GetOwner(typeof(SecurityIdentifier)));
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>();
        var rule = Assert.Single(rules, r => r.IdentityReference.Equals(sid));
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
        Assert.True(rule.PipeAccessRights.HasFlag(PipeAccessRights.ReadWrite));
        Assert.False(rule.PipeAccessRights.HasFlag(PipeAccessRights.CreateNewInstance));
        Assert.Equal(PipeTransmissionMode.Byte, pipe.TransmissionMode);
    }

    [Fact]
    public async Task OtherProgramCannotObtainAnAgentToken()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        using var isolated = new NamedPipeHubServer(mock, identity, process.SessionId, Environment.ProcessPath!,
            Path.Combine(AppContext.BaseDirectory, "UniHub.SessionAgent.exe"), (_, _) => throw new InvalidOperationException(),
            ui + ".isolated", agent + ".isolated");
        var serving = isolated.RunAsync(Token);
        using var impostor = LocalPipe.Client(agent + ".isolated");
        await impostor.ConnectAsync(Token);
        await AssertClosed(impostor);
        isolated.Revoke();
        await serving.WaitAsync(Token);
    }

    [Fact]
    public async Task ServiceCanRevokeWithoutAnAgentReport()
    {
        using var pipe = LocalPipe.Client(ui);
        await pipe.ConnectAsync(Token);
        await Frames.ReadAsync<Welcome>(pipe, Token);
        server.Revoke();
        await AssertClosed(pipe);
        await running.WaitAsync(Token);
    }

    [Fact]
    public async Task AbruptDisconnectMidFrameLeavesSlotAvailableForNextClient()
    {
        // Keep the other three UI workers busy so the disconnected slot must recover.
        using var first = LocalPipe.Client(ui);
        using var second = LocalPipe.Client(ui);
        using var third = LocalPipe.Client(ui);
        foreach (var client in new[] { first, second, third })
        {
            await client.ConnectAsync(Token);
            await Frames.ReadAsync<Welcome>(client, Token);
        }
        using (var broken = LocalPipe.Client(ui))
        {
            await broken.ConnectAsync(Token);
            await Frames.ReadAsync<Welcome>(broken, Token);
            await broken.WriteAsync(new byte[] { 4, 0, 0, 0, 1 }, Token);
        }

        var state = await new NamedPipeHubClient(ui, false).PullAsync(Token);
        Assert.Equal(15, state.Devices.Count);
        Assert.False(running.IsCompleted);
    }

    [Fact]
    public async Task RealPipeCarriesFullSnapshotAndTypedWrites()
    {
        var client = new NamedPipeHubClient(ui, false);
        var state = await client.PullAsync(Token);
        Assert.Equal(15, state.Devices.Count);
        Assert.NotEmpty(state.Scenes);
        var matrix = state.Devices["he"].Find<KeyboardMatrix>()!;
        Assert.Equal(83, matrix.Keys.Length);
        Assert.Equal(10, matrix.Effects.Length);
        var edit = new SetKeyDeadzone(matrix.Keys[0].KeyId, .24m, .26m, Confirmed: true);
        var changed = await client.ExecuteAsync(new Write("he", edit), Token);
        Assert.True(changed.Success);
        var key = changed.State.Devices["he"].Find<KeyboardMatrix>()!.Keys[0];
        Assert.Equal(.20m, key.TopDeadzoneMm);
        Assert.Equal(.30m, key.BottomDeadzoneMm);
        var lights = await client.ExecuteAsync(new Write("memory", new SetMemoryLight(MemoryAction.ColorCycle, Speed: 3, Dimm: 2)), Token);
        Assert.True(lights.Success);
        Assert.Equal(3, lights.State.Devices["memory"].Find<Lighting>()!.Memory!.Modules[1].Speed);
        var mouse = state.Devices.Values.Single(x => x.Find<Dpi>() != null);
        var dpi = mouse.Find<Dpi>()!;
        var reply = await client.ExecuteAsync(new Write(mouse.Id, new SetDpi(dpi.Stages, 0)), Token);
        Assert.True(reply.Success);
        Assert.Equal(0, reply.State.Devices[mouse.Id].Find<Dpi>()!.ActiveIndex);
        Assert.True((await client.ExecuteAsync(new SetCompetitive(true), Token)).State.Competitive);
    }

    [Fact]
    public async Task AgentPollAndClientRoleChecks()
    {
        var client = new NamedPipeAgentClient(agent, false);
        Assert.Equal("app", (await client.ReportAsync(new(SessionEventKind.Poll), Token)).ManualActionId);
        await Assert.ThrowsAsync<InvalidDataException>(async () => await new NamedPipeHubClient(agent, false).PullAsync(Token));
        await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await new NamedPipeAgentClient(ui, false).ReportAsync(new(SessionEventKind.Poll), Token));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(async () =>
            await new NamedPipeHubClient(ui, true).PullAsync(Token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ServerRejectsWrongFrameEvenWithValidToken(bool uiEndpoint)
    {
        using var pipe = LocalPipe.Client(uiEndpoint ? ui : agent);
        await pipe.ConnectAsync(Token);
        var hello = await Frames.ReadAsync<Welcome>(pipe, Token);
        if (uiEndpoint)
            await Frames.WriteAsync(pipe, new AgentRequest(hello.Token, new(SessionEventKind.Locked)), Token);
        else
            await Frames.WriteAsync(pipe, new UiRequest(hello.Token, new SetCompetitive(true)), Token);
        await AssertClosed(pipe);
        Assert.False((await new NamedPipeHubClient(ui, false).PullAsync(Token)).Competitive);
    }

    [Theory]
    [InlineData(SessionEventKind.Locked)]
    [InlineData(SessionEventKind.SwitchedAway)]
    public async Task RevocationClosesBothPipesAndRejectsStaleSession(SessionEventKind kind)
    {
        SessionEventKind? recorded = null;
        server.SessionRevoked += reason => recorded = reason;
        using var first = LocalPipe.Client(ui);
        await first.ConnectAsync(Token);
        var old = await Frames.ReadAsync<Welcome>(first, Token);
        using var other = LocalPipe.Client(agent);
        await other.ConnectAsync(Token);
        var hello = await Frames.ReadAsync<Welcome>(other, Token);
        await Frames.WriteAsync(other, new AgentRequest(hello.Token, new(kind)), Token);
        await AssertClosed(first);
        await AssertClosed(other);
        await running.WaitAsync(Token);
        Assert.Equal(kind, recorded);
        server.Dispose();
        await InitializeAsync();
        using var fresh = LocalPipe.Client(ui);
        await fresh.ConnectAsync(Token);
        Assert.NotEqual(old.Token, (await Frames.ReadAsync<Welcome>(fresh, Token)).Token);
        await Frames.WriteAsync(fresh, new UiRequest(old.Token, new SetCompetitive(true)), Token);
        await AssertClosed(fresh);
        Assert.False((await mock.PullAsync(Token)).Competitive);
    }

    private async Task AssertClosed(NamedPipeClientStream pipe)
    {
        try { Assert.Equal(0, await pipe.ReadAsync(new byte[1], Token)); }
        catch (IOException) { }
    }
}
