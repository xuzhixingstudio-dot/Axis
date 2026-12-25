namespace UniHub.Core.Tests;

public sealed class TrayIconPolicyTests
{
    // Exercise the same scheduler contract as the Host, without a Windows message loop or sleeps.
    private sealed class Shell
    {
        public TrayRegistrationState State { get; }
        public bool Available { get; set; }
        public int Hint { get; set; } = 1460;
        public int Calls { get; private set; }
        public int Stops { get; private set; }
        public Action? Tick { get; private set; }
        public List<TimeSpan> Delays { get; } = [];

        public Shell()
        {
            State = new(() =>
            {
                Calls++;
                return (Available, Hint);
            }, (delay, retry) =>
            {
                Assert.Null(Tick);
                Delays.Add(delay);
                Tick = retry;
                return () =>
                {
                    Assert.Same(retry, Tick);
                    Stops++;
                    Tick = null;
                };
            });
        }

        public void Fire()
        {
            var callback = Tick;
            Assert.NotNull(callback);
            Tick = null;
            callback();
        }

        public void Exhaust()
        {
            State.Start();
            for (var i = 0; i < 4; i++) Fire();
        }
    }

    [Fact]
    public void FirstSuccessDoesNotSchedule()
    {
        var shell = new Shell { Available = true };
        shell.State.Start();
        Assert.True(shell.State.IsRegistered);
        Assert.Equal(1, shell.Calls);
        Assert.Empty(shell.Delays);
        Assert.Null(shell.State.Diagnostics.ShellErrorHint);
    }

    [Fact]
    public void FirstFailureKeepsOwnerAliveForRecovery()
    {
        var shell = new Shell();
        shell.State.Start();
        Assert.False(shell.State.IsRegistered);
        Assert.Equal(new TrayRegistrationDiagnostics(TrayRegistrationTrigger.Startup, 1, false, 1460,
            TimeSpan.FromMilliseconds(250)), shell.State.Diagnostics);
        shell.Available = true;
        shell.Fire();
        Assert.True(shell.State.IsRegistered);
        Assert.Equal(2, shell.State.Diagnostics.Attempt);
        Assert.Null(shell.State.Diagnostics.ShellErrorHint);
        Assert.Null(shell.Tick);
    }

    [Fact]
    public void ZeroLastErrorCannotOverrideShellFailure()
    {
        var shell = new Shell { Hint = 0 };
        shell.State.Start();
        Assert.False(shell.State.IsRegistered);
        Assert.Equal(0, shell.State.Diagnostics.ShellErrorHint);
        Assert.NotNull(shell.Tick);
    }

    [Fact]
    public void UsesFourIncreasingOneShotDelays()
    {
        var shell = new Shell();
        shell.Exhaust();
        Assert.Equal([250d, 1000d, 2000d, 5000d], shell.Delays.Select(d => d.TotalMilliseconds));
    }

    [Fact]
    public void ExhaustionStopsPollingAndStartCannotBypassLimit()
    {
        var shell = new Shell();
        shell.Exhaust();
        shell.State.Start();
        Assert.Equal(5, shell.Calls);
        Assert.Null(shell.Tick);
        Assert.Null(shell.State.Diagnostics.RetryAfter);
        Assert.False(shell.State.IsRegistered);
    }

    [Fact]
    public void LastAllowedRetryCanSucceed()
    {
        var shell = new Shell();
        shell.State.Start();
        for (var i = 0; i < 3; i++) shell.Fire();
        shell.Available = true;
        shell.Fire();
        Assert.True(shell.State.IsRegistered);
        Assert.Equal(5, shell.Calls);
        Assert.Null(shell.Tick);
    }

    [Fact]
    public void StartingOrWakingRegisteredOwnerNeverAddsTwice()
    {
        var shell = new Shell { Available = true };
        shell.State.Start();
        shell.State.Start();
        shell.State.OnWake();
        Assert.Equal(1, shell.Calls);
        Assert.Null(shell.Tick);
    }

    [Fact]
    public void TaskbarCreatedRebuildsRegisteredOwner()
    {
        var shell = new Shell { Available = true };
        shell.State.Start();
        shell.State.OnTaskbarCreated();
        Assert.True(shell.State.IsRegistered);
        Assert.Equal(2, shell.Calls);
        Assert.Equal(TrayRegistrationTrigger.TaskbarCreated, shell.State.Diagnostics.Trigger);
        Assert.Equal(1, shell.State.Diagnostics.Attempt);
    }

    [Fact]
    public void FailedRebuildClearsRegisteredFlagUntilRetrySucceeds()
    {
        var shell = new Shell { Available = true };
        shell.State.Start();
        shell.Available = false;
        shell.State.OnTaskbarCreated();
        Assert.False(shell.State.IsRegistered);
        Assert.Equal(TimeSpan.FromMilliseconds(250), Assert.Single(shell.Delays));
        shell.Available = true;
        shell.Fire();
        Assert.True(shell.State.IsRegistered);
        Assert.Null(shell.Tick);
    }

    [Fact]
    public void TaskbarCreatedAfterExhaustionRestartsFullBudget()
    {
        var shell = new Shell();
        shell.Exhaust();
        shell.State.OnTaskbarCreated();
        Assert.Equal(1, shell.State.Diagnostics.Attempt);
        for (var i = 0; i < 4; i++) shell.Fire();
        Assert.Equal(10, shell.Calls);
        Assert.Equal(shell.Delays.Take(4), shell.Delays.Skip(4));
        Assert.Null(shell.Tick);
    }

    [Fact]
    public void WakeRecoversImmediatelyAfterExhaustion()
    {
        var shell = new Shell();
        shell.Exhaust();
        shell.Available = true;
        shell.State.OnWake();
        Assert.True(shell.State.IsRegistered);
        Assert.Equal(6, shell.Calls);
        Assert.Equal(TrayRegistrationTrigger.Wake, shell.State.Diagnostics.Trigger);
        Assert.Null(shell.Tick);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NewTriggerReplacesPendingTimerAndRejectsOldTick(bool wake)
    {
        var shell = new Shell();
        shell.State.Start();
        shell.Fire();
        var stale = shell.Tick!;
        if (wake) shell.State.OnWake();
        else shell.State.OnTaskbarCreated();
        Assert.Equal(1, shell.Stops);
        Assert.Equal(3, shell.Calls);
        Assert.Equal(TimeSpan.FromMilliseconds(250), shell.Delays.Last());
        stale();
        Assert.Equal(3, shell.Calls);
        shell.Available = true;
        shell.Fire();
        Assert.True(shell.State.IsRegistered);
        Assert.Null(shell.Tick);
    }

    [Fact]
    public void ReplayedTickCannotAddAfterSuccess()
    {
        var shell = new Shell();
        shell.State.Start();
        var stale = shell.Tick!;
        shell.Available = true;
        shell.Fire();
        stale();
        Assert.Equal(2, shell.Calls);
        Assert.True(shell.State.IsRegistered);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void OnlyRegisteredMinimizedLaunchCanHide(bool minimized, bool registered, bool hidden) =>
        Assert.Equal(hidden, TrayRegistrationState.CanStartHidden(minimized, registered));

    [Fact]
    public void ExitStopsTimerAndIgnoresLateEvents()
    {
        var shell = new Shell();
        shell.State.Start();
        var stale = shell.Tick!;
        shell.State.Dispose();
        shell.State.Dispose();
        shell.Available = true;
        stale();
        shell.State.OnWake();
        shell.State.OnTaskbarCreated();
        shell.State.Start();
        Assert.Equal(1, shell.Stops);
        Assert.Equal(1, shell.Calls);
        Assert.Null(shell.Tick);
        Assert.Null(shell.State.Diagnostics.RetryAfter);
        Assert.False(shell.State.IsRegistered);
    }

    [Fact]
    public void ModeSwitchDoesNotResurrectOldWindow()
    {
        var old = new Shell();
        old.State.Start();
        var stale = old.Tick!;
        old.State.Dispose();
        var current = new Shell { Available = true };
        current.State.Start();
        stale();
        Assert.Equal(1, old.Stops);
        Assert.Equal(1, old.Calls);
        Assert.False(old.State.IsRegistered);
        Assert.True(current.State.IsRegistered);
        Assert.Equal(1, current.Calls);
    }

    [Fact]
    public void DisposedRegistrationCannotBeRebuilt()
    {
        var shell = new Shell { Available = true };
        shell.State.Start();
        shell.State.Dispose();
        shell.State.OnTaskbarCreated();
        shell.State.OnWake();
        Assert.False(shell.State.IsRegistered);
        Assert.Equal(1, shell.Calls);
    }

    [Fact]
    public void DestructionInsideShellCallCannotArmTimerOrPublishSuccess()
    {
        foreach (var success in new[] { true, false })
        {
            TrayRegistrationState? state = null;
            state = new(() =>
            {
                state!.Dispose();
                return (success, 0);
            }, (_, _) => throw new InvalidOperationException("Timer armed after disposal."));
            state.Start();
            Assert.False(state.IsRegistered);
            Assert.Null(state.Diagnostics.RetryAfter);
        }
    }
}
