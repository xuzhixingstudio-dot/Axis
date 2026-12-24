using UniHub.Shared;

namespace UniHub.Adapter.PlatformSensors;

internal sealed class PlatformIdentity(BoardIdentity board, string? processor, CpuIdentity cpu)
{
    internal BoardIdentity Board { get; } = board with { VirtualGuest = board.VirtualGuest || cpu.Guest };
    internal CpuProfile? Profile { get; } = CpuProfile.Match(board, processor, cpu);

    internal BoardBenefitReport Assess()
    {
        var approval = BoardApprovalPolicy.Evaluate(Board);
        string? veto = approval.Reason is BoardDenial.MobileOrLaptop or BoardDenial.Server or BoardDenial.VirtualMachine
            ? approval.Reason.ToString() : null;
        var cpuBenefit = Profile switch
        {
            null => BoardBenefit.None,
            { Confirmed: true } => BoardBenefit.Confirmed,
            _ => BoardBenefit.Likely
        };
        var cpuReason = Profile switch
        {
            null => veto ?? (Board == default ? "MissingSystemIdentity" : "UnknownCpu"),
            { Intel: true } => "IntelDesktop",
            _ => "RyzenDesktop"
        };
        // Confirmed denotes a hardware combination already sampled by the project,
        // not a promise that the local driver is present or a fan is connected.
        return new(cpuBenefit, Profile?.Keys ?? [], cpuReason,
            approval.Path switch
            {
                SuperIoPath.Nct6687 => BoardBenefit.Confirmed,
                SuperIoPath.Unapproved => BoardBenefit.None,
                _ => BoardBenefit.Likely
            },
            approval.Path switch
            {
                SuperIoPath.Nct6687 => ["board.system", "board.cpu", "vrm", "pch", "fan.1", "pump.1"],
                SuperIoPath.Nct679x => ["board.system", "board.cpu", "fan.1"],
                SuperIoPath.Ite => ["board.ite.temp.1", "fan.1"],
                _ => []
            }, approval.Reason?.ToString() ?? approval.Path.ToString());
    }
}

public sealed class BoardBenefitSource : IBoardBenefitSource
{
    // Assessment never instantiates a PawnIO module or queries sensor values.
    public Task<BoardBenefitReport> AssessAsync(CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows())
                return new BoardBenefitReport(BoardBenefit.None, [], "WindowsRequired", BoardBenefit.None, [], "WindowsRequired");
            var platform = Probe.Identify();
            cancellationToken.ThrowIfCancellationRequested();
            return platform.Assess();
        }, cancellationToken);
}
