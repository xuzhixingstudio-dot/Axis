using System.Diagnostics;
using System.Text.Json;
using UniHub.Core.Protocols;

namespace UniHub.Core.Tests;

public sealed class DevicePackTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("UniHub-packs-");
    private static readonly string Packs = Path.Combine(Repository(), "protocols", "packs");
    private static readonly int BuiltInCount = Directory.GetFiles(Packs, "*.json").Length;
    private DevicePackLoader Loader => new(Packs, root.FullName);
    private ProtocolMatcher Matcher => new(Loader.Load());
    private const string Sample = """
        {
          "version":1, "id":"community-demo", "license":"MIT", "verifiedOnHardware":true,
          "forbiddenOpcodes":["firmware","bootloader","flash","ota","bios","vbios"],
          "rules":[{
            "protocolFamily":"hidpp2","vid":"046d","pid":"BEEF",
            "usagePage":"FF00","reportLength":20,"permission":"controlled-write",
            "capabilities":["battery"],"declarativeControls":["surface.quality","dock.indicator"]
          }]
        }
        """;

    [Theory]
    [InlineData(null)]
    [InlineData("Pearl White")]
    public void OptionalEnglishColorway(string? english)
    {
        var extra = english == null ? "" : $",\"labelEn\":\"{english}\"";
        Write(Sample.Replace("\"vid\"", $"\"colorways\":[{{\"key\":\"white\",\"label\":\"白\",\"swatch\":\"#FFFFFF\"{extra}}}],\"vid\""));
        var options = Matcher.Match(new(0x046D, 0xBEEF, 2, 0xFF00, 1, 20)).Rule!.Colorways!.Options;
        Assert.Equal(english, Assert.Single(options).LabelEn);
    }

    [Fact]
    public void UnequalCollectionLengthsMatchAndExportIndependently()
    {
        var device = new HardwareFingerprint(0x046D, 0xBEEF, 2, 0xFF00, 1)
            { InputLength = 20, OutputLength = 7, FeatureLength = 64 };
        Assert.Equal(MatchKind.Family, Matcher.Match(device).Kind);
        using var doc = JsonDocument.Parse(HardwareFingerprintExporter.Export([device], Matcher));
        var item = doc.RootElement[0];
        Assert.Equal(20, item.GetProperty("inputLength").GetInt32());
        Assert.Equal(7, item.GetProperty("outputLength").GetInt32());
        Assert.Equal(64, item.GetProperty("featureLength").GetInt32());
    }

    private static string Repository()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "UniHub.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("UniHub.sln");
    }

    private void Write(string json, string name = "demo.json") =>
        File.WriteAllText(Path.Combine(root.FullName, name), json);

    public void Dispose() => root.Delete(recursive: true);

    [Fact]
    public void LoadsAllBuiltInsWithoutRequiringUserDirectory()
    {
        var report = new DevicePackLoader(Packs, Path.Combine(root.FullName, "missing")).Load();
        Assert.Empty(report.Diagnostics);
        Assert.True(report.Packs.Length >= 8);
        Assert.Equal(Directory.GetFiles(Packs, "*.json").Select(Path.GetFileNameWithoutExtension).Order(),
            report.Packs.Select(p => p.Id));
        Assert.All(report.Packs, p => Assert.Equal(PackSource.BuiltIn, p.Source));
    }

    [Theory]
    [InlineData(0x1532, 0x00E6, 3, 0x000C, 91, "hid-feature-90")]
    [InlineData(0x1532, 0x00E5, 3, 0x000C, 91, "hid-feature-90")]
    [InlineData(0x0B05, 0x1C7D, 1, 0xFF00, 65, "hid-io-65")]
    [InlineData(0x0B05, 0x1ACE, 4, 0x0059, 51, "lamp-array")]
    [InlineData(0x054C, 0x0FA8, 5, 0xFF04, 64, "hid-ff04-64")]
    [InlineData(0x054C, 0x0E53, 3, 0x000C, 2, "usb-audio")]
    [InlineData(0x054C, 0x0EBF, 3, 0xFF00, 64, "usb-audio")]
    [InlineData(0x0DB0, 0x0076, 0, 0xFF00, 761, "hid-ff00-761")]
    public void ExactCollectionPrecedesFamily(ushort vid, ushort pid, byte mi, ushort page, ushort length, string family)
    {
        var match = Matcher.Match(new(vid, pid, mi, page, 1, length));
        Assert.Equal(MatchKind.Exact, match.Kind);
        Assert.Equal(family, match.Rule!.ProtocolFamily);
        Assert.False(match.ControlledWriteCandidate);
    }

    [Theory]
    [InlineData(0x1532, 0x000C, 1, 91, "hid-feature-90")]
    [InlineData(0x0B05, 0xFF00, 1, 65, "hid-io-65")]
    [InlineData(0x054C, 0xFF04, 1, 64, "hid-ff04-64")]
    [InlineData(0x0DB0, 0xFF00, 1, 761, "hid-ff00-761")]
    [InlineData(0x046D, 0xFF00, 2, 20, "hidpp2")]
    [InlineData(0x046D, 0xFF00, 1, 7, "hidpp2")]
    [InlineData(0x1234, 0xFF60, 0x61, 33, "via-raw")]
    [InlineData(0x1234, 0x0059, 1, 42, "lamp-array")]
    public void DiscoveryNeedsNoModel(ushort vid, ushort page, ushort usage, ushort length, string family)
    {
        var match = Matcher.Match(new(vid, 0xABCD, 0, page, usage, length));
        Assert.Equal(MatchKind.Family, match.Kind);
        Assert.Equal(family, match.Rule!.ProtocolFamily);
        Assert.False(match.ControlledWriteCandidate);
    }

    [Fact]
    public void UnknownOrContradictoryEvidenceCannotSelectExactRule()
    {
        var matcher = Matcher;
        Assert.Equal(MatchKind.Unknown, matcher.Match(new()).Kind);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(0x046D, 1)).Kind);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(0x1234, 1, 0, 0xFF60, 2, 33)).Kind);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(0x0DB0, 0x0076, 0, 0xFF00, 1, 761, ReportId: 0x51)).Kind);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(0x054C, 0x0FA8, 5, 0xFF13, 1, 62)).Kind);
        Assert.Equal(MatchKind.Family, matcher.Match(new(0x054C, 0x0FA8, 3, 0xFF04, 1, 64)).Kind);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(DisplayEdid: "garbage")).Kind);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(0x10DE, 0x2B87)).Kind);
    }

    [Fact]
    public void DisplayAndPlatformRulesUseSeparateEvidence()
    {
        var matcher = Matcher;
        var display = matcher.Match(new(DisplayEdid: "sny0838"));
        Assert.True(display.ControlledWriteCandidate);
        Assert.Contains((byte)0x1A, display.Rule!.VcpCodes);
        Assert.Equal(MatchKind.Family, matcher.Match(new(DisplayEdid: "ABC0123")).Kind);
        Assert.Equal(MatchKind.Exact, matcher.Match(new(0x10DE, 0x2B87, Nvml: true)).Kind);
        Assert.Equal(MatchKind.Family, matcher.Match(new(0x10DE, 0x1234, Nvml: true)).Kind);
        Assert.Equal(MatchKind.Exact, matcher.Match(new(ChipId: 0xD592)).Kind);
        Assert.Equal(MatchKind.Family, matcher.Match(new(ChipId: 0xD42B)).Kind);
        Assert.Equal("NCT6798", matcher.Match(new(ChipId: 0xD42B)).Rule!.Model);
        Assert.Equal(MatchKind.Unknown, matcher.Match(new(ChipId: 0xDEAD)).Kind);
    }

    [Fact]
    public void ReloadMergesAndReplacesByIdWithoutMutatingPreviousSnapshotOrGrantingWrites()
    {
        var loader = Loader;
        var old = loader.Load();
        var device = new HardwareFingerprint(0x046D, 0xBEEF, 2, 0xFF00, 1, 20);
        Write(Sample);
        var merged = loader.Load();
        Assert.Empty(merged.Diagnostics);
        Assert.Equal(BuiltInCount + 1, merged.Packs.Length);
        var exact = new ProtocolMatcher(merged).Match(device);
        Assert.Equal(MatchKind.Exact, exact.Kind);
        Assert.Equal(PackSource.User, exact.Pack!.Source);
        Assert.False(exact.ControlledWriteCandidate);
        Assert.Contains(ControlPolicy.DockLight, exact.Rule!.DeclarativeControls);
        Write(Sample.Replace("community-demo", "logitech-hidpp2-family"));
        var replaced = loader.Load();
        Assert.Equal(BuiltInCount, replaced.Packs.Length);
        Assert.Equal(MatchKind.Unknown, new ProtocolMatcher(replaced).Match(device with { Pid = 1 }).Kind);
        Assert.Equal(MatchKind.Family, new ProtocolMatcher(old).Match(device).Kind);
        Write("{");
        Assert.Equal(MatchKind.Family, new ProtocolMatcher(loader.Load()).Match(device).Kind);
    }

    [Theory]
    [InlineData("0451", "ace1")]
    [InlineData("3679", "0001")]
    [InlineData("18d1", "D002")]
    public void BlockedPairsCannotUseGenericRulesEither(string vid, string pid)
    {
        Write(Sample.Replace("046d", vid).Replace("BEEF", pid));
        var report = Loader.Load();
        Assert.Contains("Forbidden", Assert.Single(report.Diagnostics).Message);
        Assert.Equal(BuiltInCount, report.Packs.Length);
        Assert.Equal(MatchKind.Unknown, new ProtocolMatcher(report).Match(new(
            Convert.ToUInt16(vid, 16), Convert.ToUInt16(pid, 16), 0, 0xFF60, 0x61, 33)).Kind);
    }

    [Theory]
    [InlineData("firmware.update")]
    [InlineData("BOOTLOADER")]
    [InlineData("flash.write")]
    [InlineData("Ota")]
    [InlineData(@"ot\u0061")]
    [InlineData("BIOS")]
    [InlineData("vbios")]
    [InlineData("raw.send")]
    [InlineData("lighting.unapproved")]
    public void OnlyHostOperationsCanBeBound(string operation)
    {
        Write(Sample.Replace("dock.indicator", operation));
        Assert.Contains("Unapproved", Assert.Single(Loader.Load().Diagnostics).Message);
    }

    [Theory]
    [InlineData("community-demo", "../escape")]
    [InlineData("community-demo", @"\uD800")]
    [InlineData("hidpp2", "firmware")]
    [InlineData("battery", "flash")]
    [InlineData("controlled-write", "read")]
    [InlineData("battery", "rgb")]
    [InlineData("20,", "0,")]
    [InlineData("046d", "0x046D")]
    [InlineData("license", "other")]
    [InlineData("MIT", "unknown")]
    [InlineData("ota", "flash")]
    [InlineData("\"version\":1", "\"version\":1,\"version\":1")]
    [InlineData("\"version\":1", "\"version\":1,\"opcode\":\"ota\"")]
    [InlineData("\"version\":1", "\"version\":1,\"path\":\"../file\"")]
    public void InvalidDeclarationIsIsolated(string original, string replacement)
    {
        Write(Sample.Replace(original, replacement), "broken.json");
        Write(Sample);
        var report = Loader.Load();
        Assert.Equal(BuiltInCount + 1, report.Packs.Length);
        Assert.Equal("broken.json", Assert.Single(report.Diagnostics).FileName);
    }

    [Fact]
    public void MalformedOversizedMissingAndDuplicateFilesHaveIndividualDiagnostics()
    {
        Write("[", "a.json");
        Write(new string(' ', 128 * 1024 + 1), "b.json");
        Write("{}", "c.json");
        Write(Sample, "d.json");
        Write(Sample, "e.json");
        var report = Loader.Load();
        Assert.Equal(BuiltInCount + 1, report.Packs.Length);
        Assert.Equal(["a.json", "b.json", "c.json", "e.json"], report.Diagnostics.Select(d => d.FileName));
        Assert.Contains("version", report.Diagnostics[2].Message);
    }

    [Fact]
    public void TraversalAndLinkedAncestorsAreRejectedBeforeEnumeration()
    {
        var target = root.CreateSubdirectory("target");
        target.CreateSubdirectory("packs");
        Write(Sample, Path.Combine("target", "packs", "file.json"));
        var link = Path.Combine(root.FullName, "link.json");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                    "New-Item -ItemType Junction -Path $env:PACK_LINK -Target $env:PACK_TARGET -ErrorAction Stop | Out-Null" },
                Environment = { ["PACK_LINK"] = link, ["PACK_TARGET"] = target.FullName }
            };
            using var process = Process.Start(start)!;
            Assert.True(process.WaitForExit(15000));
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, target.FullName);
        try
        {
            Assert.Contains("Reparse", Assert.Single(Loader.Load().Diagnostics).Message);
            foreach (var folder in new[] { link, Path.Combine(link, "packs"), Path.Combine(target.FullName, "..", "target", "packs") })
            {
                var report = new DevicePackLoader(Packs, folder).Load();
                Assert.Equal(BuiltInCount, report.Packs.Length);
                Assert.Equal(PackSource.User, Assert.Single(report.Diagnostics).Source);
            }
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void ExportUsesOnlyPublicFieldsEvenWithHostileMetadata()
    {
        Write(Sample.Replace("community-demo", "private-user").Replace("\"vid\"", "\"model\":\"SecretSerial123 192.168.1.9\",\"vid\""));
        var device = JsonSerializer.Deserialize<HardwareFingerprint>("""
            {"Vid":1133,"Pid":48879,"Interface":2,"UsagePage":65280,"Usage":1,"ReportLength":20,
             "UserName":"private-user","SerialNumber":"SecretSerial123","Ip":"192.168.1.9","Path":"C:\\Users\\private-user"}
            """)!;
        var json = HardwareFingerprintExporter.Export([device, new(DisplayEdid: "SNY0838"),
            new(DisplayEdid: @"C:\Users\private-user\SecretSerial123 192.168.1.9"), new(ChipId: 0xD592)], Matcher);
        using var doc = JsonDocument.Parse(json);
        foreach (var item in doc.RootElement.EnumerateArray())
            Assert.Equal(["vid", "pid", "interface", "usagePage", "reportLength", "inputLength", "outputLength",
                "featureLength", "displayEdid", "chipId", "matchStatus", "suggestedProtocolFamily"],
                item.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Exact", doc.RootElement[0].GetProperty("matchStatus").GetString());
        Assert.Equal("hidpp2", doc.RootElement[0].GetProperty("suggestedProtocolFamily").GetString());
        Assert.Equal("Unknown", doc.RootElement[2].GetProperty("matchStatus").GetString());
        Assert.Equal("SNY0838", doc.RootElement[1].GetProperty("displayEdid").GetString());
        Assert.Equal("D592", doc.RootElement[3].GetProperty("chipId").GetString());
        foreach (var secret in new[] { "private-user", "SecretSerial123", "192.168", "Users" })
            Assert.DoesNotContain(secret, json);
    }
}
