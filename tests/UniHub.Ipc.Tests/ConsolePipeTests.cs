using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using UniHub.Ipc;

namespace UniHub.Ipc.Tests;

public sealed class ConsolePipeTests
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier User = new("S-1-5-21-1-2-3-1001");
    private static readonly SecurityIdentifier Logon = new("S-1-5-5-11-22");
    private static readonly string Image = LocalPipe.ConsolePeer(false);

    private static PipeSecurity ConsoleAcl()
    {
        var acl = new PipeSecurity();
        acl.SetOwner(Admins);
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new(Admins, PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new(Logon, PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return acl;
    }

    [Fact]
    public void ProtectedAdministratorPipeAllowsUacTokenOpenDenial()
    {
        Assert.True(LocalPipe.ConsolePipeMatches(2, false, 2, ConsoleAcl(), Logon));
        Assert.Equal("UniHub.Daemon.exe", Path.GetFileName(Image));
        Assert.True(LocalPipe.ConsoleProcessMatches(Image, User, () => new(5)));
        Assert.True(LocalPipe.ConsoleProcessMatches(Image.ToUpperInvariant(), User, () => new(0, User, 1)));
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, true, 1)]
    [InlineData(1, false, 0)]
    [InlineData(1, false, 2)]
    public void RequiresInteractiveNonAdminInSameSession(int client, bool admin, int server)
    {
        Assert.False(LocalPipe.ConsolePipeMatches(client, admin, server, ConsoleAcl(), Logon));
    }

    [Fact]
    public void AdminGrantCannotSubstituteForAdminOwnership()
    {
        var acl = ConsoleAcl();
        acl.SetOwner(User);
        Assert.False(LocalPipe.ConsolePipeMatches(1, false, 1, acl, Logon));
        acl.SetOwner(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
        Assert.False(LocalPipe.ConsolePipeMatches(1, false, 1, acl, Logon));
    }

    [Fact]
    public void RejectsUnprotectedAclWrongLogonExtraGrantsOrInstanceCreation()
    {
        var acl = ConsoleAcl();
        Assert.False(LocalPipe.ConsolePipeMatches(1, false, 1, acl, new("S-1-5-5-11-23")));
        acl.SetAccessRuleProtection(false, false);
        Assert.False(LocalPipe.ConsolePipeMatches(1, false, 1, acl, Logon));
        acl = ConsoleAcl();
        acl.AddAccessRule(new(User, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        Assert.False(LocalPipe.ConsolePipeMatches(1, false, 1, acl, Logon));
        acl = ConsoleAcl();
        acl.AddAccessRule(new(Logon, PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
        Assert.False(LocalPipe.ConsolePipeMatches(1, false, 1, acl, Logon));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("UniHub.Daemon.exe")]
    [InlineData(@"C:\Temp\UniHub.Daemon.exe")]
    [InlineData(@"C:\Temp\UniHub.Daemon.exe.bak")]
    public void FailedImageQueryOrUnexpectedPathRejectsBeforeTokenFallback(string? image)
    {
        Assert.False(LocalPipe.ConsoleProcessMatches(image, User, () => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(87)]
    [InlineData(1314)]
    public void OtherOpenErrorsFailClosed(int error)
    {
        Assert.False(LocalPipe.ConsoleProcessMatches(Image, User, () => new(error)));
    }

    [Fact]
    public void ReadableTokenRequiresSuccessfulQueriesSameUserAndElevation()
    {
        Assert.False(LocalPipe.ConsoleProcessMatches(Image, User, () => default));
        Assert.False(LocalPipe.ConsoleProcessMatches(Image, User, () => new(0, null, 1)));
        Assert.False(LocalPipe.ConsoleProcessMatches(Image, User, () => new(0, Admins, 1)));
        Assert.False(LocalPipe.ConsoleProcessMatches(Image, User, () => new(0, User, 0)));
        Assert.False(LocalPipe.ConsoleProcessMatches(Image, User, () => new(0, User, 2)));
    }

    [Fact]
    public async Task OrdinaryListenerWithProtectedDaclIsNotAConsoleDaemon()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var name = $"UniHub.Tests.Console.{Guid.NewGuid()}";
        using var server = LocalPipe.Listen(name, LocalPipe.LogonSid(identity), true);
        using var client = LocalPipe.Client(name);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var connected = server.WaitForConnectionAsync(deadline.Token);
        await client.ConnectAsync(deadline.Token);
        await connected;
        Assert.True(client.GetAccessControl().AreAccessRulesProtected);
        Assert.False(LocalPipe.IsConsole(client));
        Assert.False(LocalPipe.IsService(client));
    }
}
