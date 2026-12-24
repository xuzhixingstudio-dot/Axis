using UniHub.Core.Firmware;

namespace UniHub.Core.Tests;

public sealed class SetupContractTests
{
    [Fact]
    public void CpuAndBoardBenefitsRemainIndependent()
    {
        var report = new BoardBenefitReport(BoardBenefit.Confirmed, ["cpu.power"], "supported",
            BoardBenefit.None, [], "unsupported");
        var status = new BoardSetupStatus(BoardSetupPhase.Offer, BoardBenefit.Confirmed, report, true, false, false);
        Assert.Equal("cpu.power", Assert.Single(status.BenefitReport.CpuReadings));
        Assert.Equal(BoardBenefit.None, status.BenefitReport.Board);
        Assert.Empty(status.BenefitReport.BoardReadings);
        Assert.Equal("unsupported", status.BenefitReport.BoardReasonCode);
    }

    [Fact]
    public void SetupPolicyIsIsolatedAtFirstRequestAndRedirect()
    {
        var hosts = new[] { "setup.example" };
        var policy = new FirmwareCatalog.DownloadPolicy(hosts);
        var tool = FirmwareDownloaderTests.Example with { Url = "https://setup.example/tool.exe", AllowedHosts = ["setup.example"] };
        hosts[0] = "other.example";
        Assert.Equal(new Uri(tool.Url), policy.ValidateDownload(tool));
        Assert.Throws<InvalidDataException>(() => FirmwareCatalog.ValidateDownload(tool));
        Assert.Throws<InvalidDataException>(() => policy.ValidateDownload(FirmwareDownloaderTests.Example));
        Assert.False(policy.AllowedDownloadUri(new("https://other.example/tool.exe"), tool with { AllowedHosts = hosts }));
        Assert.False(policy.AllowedDownloadUri(new("http://setup.example/tool.exe"), tool));
        Assert.Throws<InvalidDataException>(() => policy.ValidateDownload(tool with { FileName = "../tool.exe" }));
    }
}
