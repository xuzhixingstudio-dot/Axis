using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using UniHub.Core.Protocols;
using UniHub.Host;
using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Ipc.Tests;

public sealed class ProtocolIntegrationTests
{
    private static string Packs([CallerFilePath] string source = "") =>
        Path.GetFullPath("../../protocols/packs", Path.GetDirectoryName(source)!);

#if HIDPP_PROBE && VIA_PROBE
    [Fact]
    public void CompiledProbesRequireMatchingInputAndOutputOnTheSameCollection()
    {
        var diagnostics = new ProtocolDiagnostics(new(Packs(), Path.Join(Packs(), "absent")),
            () => [new(0x046D, 0xBEEF, 2, 0xFF00, 1) { InputLength = 20, OutputLength = 7 },
                new(0x046D, 0xC548, 2, 0xFF00, 1) { InputLength = 20, OutputLength = 20 },
                new(0x1234, 1, 0, 0xFF60, 0x61) { InputLength = 33, OutputLength = 32 },
                new(0x1234, 1, 1, 0xFF60, 0x61) { InputLength = 32, OutputLength = 33 },
                new(0x1234, 2, 0, 0xFF60, 0x61) { InputLength = 33, OutputLength = 33 },
                new(0x1377, 0x8048, 0, 0xFF60, 0x61) { InputLength = 33, OutputLength = 33 }]);
        var cards = diagnostics.ReadCards();
        Assert.Equal(["protocol/046D:C548", "protocol/1234:0002"], cards.Select(c => c.Id));
        Assert.All(cards, d => Assert.Equal(Access.Read, Assert.Single(d.Capabilities).Value.Access));
    }
#endif

    [Fact]
    public void LiveCardsRecognizeFamilyAndExactWithoutWriteHandlers()
    {
        var diagnostics = new ProtocolDiagnostics(new(Packs(), Path.Join(Packs(), "absent")),
            () => [new(0x046D, 0xBEEF, 2, 0xFF00, 1) { InputLength = 20, FeatureLength = 64 },
                new(0x1234, 0x5678, 0, 0xFF60, 0x61) { OutputLength = 33 },
                new(0x0451, 0xACE1, 0, 0xFF60, 0x61, 33), new(0xABCD, 0x1111)]);
        var cards = diagnostics.ReadCards();
        Assert.Equal(2, cards.Length);
        Assert.Contains(cards, d => d.Label.Contains("hidpp2"));
        Assert.Contains(cards, d => d.Label.Contains("via-raw"));
        Assert.All(cards, d => Assert.Equal(Access.Read, Assert.Single(d.Capabilities).Value.Access));
    }

    [Fact]
    public async Task ReloadAndExportAreLocalAndNeverGrantAccess()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var reports = Path.Combine(temp.FullName, "reports");
            var diagnostics = new ProtocolDiagnostics(new(Packs(), temp.FullName),
                () => [new(0x046D, 0xBEEF, 1, 0xFF00, 1, 20), new(DisplayEdid: "SNY0838"),
                    new(0xABCD, 0x7788)], reports);
            using var rig = new LiveControlRig();
            using var client = new UnifiedLiveHubClient(rig.Client, false, protocols: diagnostics);
            var first = (await client.PullAsync()).Live!.Protocols!;
            Assert.Empty(first.Rejected);
            Assert.True(first.Packs.Length >= 8);
            Assert.True(first.Packs.Sum(p => p.Rules) >= 29);
            var expected = Directory.GetFiles(Packs(), "*.json").Select(path =>
            {
                using var pack = JsonDocument.Parse(File.ReadAllText(path));
                return (Id: pack.RootElement.GetProperty("id").GetString()!,
                    Rules: pack.RootElement.GetProperty("rules").GetArrayLength());
            });
            Assert.Equal(expected.Order(), first.Packs.Select(p => (p.Id, p.Rules)).Order());
            Assert.All(first.Packs, p => Assert.False(p.User));
            Assert.Equal((1, 1, 1), (first.Exact, first.Family, first.Unknown));
            File.WriteAllText(Path.Combine(temp.FullName, "local.json"), """
                {"version":1,"id":"private-name","license":"MIT","verifiedOnHardware":true,
                 "forbiddenOpcodes":["firmware","bootloader","flash","ota","bios","vbios"],
                 "rules":[{"protocolFamily":"hidpp2","vid":"046D","pid":"BEEF",
                   "permission":"controlled-write","capabilities":["dpi"]}]}
                """);
            var reload = await client.ExecuteAsync(new ReloadProtocolPacks());
            var overview = reload.State.Live!.Protocols!;
            Assert.Equal(2, overview.Exact);
            var recognized = Assert.Single(diagnostics.ReadCards());
            Assert.Contains("Exact", recognized.Details.Last());
            Assert.Equal(Access.Read, Assert.Single(recognized.Capabilities).Value.Access);
            Assert.Equal(1, Assert.Single(overview.Packs, p => p.User).Matches);
            Assert.Empty(reload.State.Devices["pointer"].Capabilities);
            Assert.False(Directory.Exists(reports));
            var reply = await client.ExecuteAsync(new ExportHardwareReport());
            var path = Assert.Single(Directory.GetFiles(reports));
            Assert.Contains(path, reply.Message);
            Assert.StartsWith("axis-hardware-report-", Path.GetFileName(path));
            var json = File.ReadAllText(path);
            Assert.Contains("SNY0838", json);
            Assert.DoesNotContain("private-name", json);
            Assert.DoesNotContain(temp.Name, json);
            using var report = JsonDocument.Parse(json);
            Assert.Equal(3, report.RootElement.GetArrayLength());
            Assert.Equal("Exact", report.RootElement[0].GetProperty("matchStatus").GetString());
            File.WriteAllText(Path.Combine(temp.FullName, "local.json"), "{}");
            var fallback = (await client.ExecuteAsync(new ReloadProtocolPacks())).State.Live!.Protocols!;
            Assert.Single(fallback.Rejected);
            Assert.Equal(1, fallback.Family);
            Assert.Empty(rig.Calls);
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public async Task StaticBrightnessRequiresConfirmationFreshReadbackAndManualRetry()
    {
        int level = 100, attempts = 0, releases = 0;
        Device Read(Device? _) => new("he", "keyboard", DeviceCategory.Keyboard, "USB", "Test",
            ImmutableDictionary<CapabilityId, Slot>.Empty
                .Add(CapabilityId.StaticBrightness, new(new StaticBrightness(level), Access.ReadWrite))
                .Add(CapabilityId.OnboardProfile, new(new OnboardProfile(6, 6), Access.Read)));
        var binding = new LivePeripheral("he", "keyboard", Read, patch =>
        {
            var command = Assert.IsType<SetStaticBrightness>(patch);
            Assert.True(command.Confirmed);
            if (++attempts > 1) level = command.Percent;
            return Outcome.Applied;
        }, () => releases++, () => { }) { Recheck = id => id == CapabilityId.StaticBrightness };
        using var rig = new LiveControlRig(bindings: [binding]);
        using var client = new UnifiedLiveHubClient(rig.Client, false);
        await client.PullAsync();
        ValueTask<Reply> Put(Patch patch) => client.ExecuteAsync(new Write("he", patch));
        Assert.Equal(Outcome.Locked, (await Put(new SetProfile(1))).Outcome);
        Assert.Equal(Outcome.ConfirmationRequired, (await Put(new SetStaticBrightness(95))).Outcome);
        Assert.Equal(Outcome.Invalid, (await Put(new SetStaticBrightness(101, true))).Outcome);
        var change = new SetStaticBrightness(95, true);
        var failure = await Put(change);
        Assert.Equal(Outcome.ReadbackMismatch, failure.Outcome);
        Assert.Contains("目标 95% · 实际 100%", failure.Message);
        Assert.Equal(Outcome.Locked, (await Put(change)).Outcome);
        Assert.True((await client.ExecuteAsync(new RetryRead("he", CapabilityId.StaticBrightness))).Success);
        Assert.Equal(1, attempts);
        Assert.True((await Put(change)).Success);
        Assert.Equal(95, level);
        await client.ExecuteAsync(new SetReleased("he", true));
        Assert.Equal(1, releases);
        Assert.Equal(Outcome.Locked, (await Put(change)).Outcome);
        Assert.Equal(2, attempts);
    }
}
