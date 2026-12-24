using UniHub.Core;
using static UniHub.Shared.ExperimentalOperation;

namespace UniHub.Core.Tests;

public sealed class ExperimentalConsentTests : IDisposable
{
    readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("axis-consent-");
    ExperimentalConsentStore Store => new(dir.FullName);
    string FilePath => Path.Combine(dir.FullName, "experimental.json");
    static ExperimentalRecord Record(string id = "mouse")
    {
        var fp = new ExperimentalDeviceFingerprint(0x046D, 0xC08B, new string('A', 64), "1", "2");
        return new(id, new(id, fp, [LogitechDpi], DateTimeOffset.UnixEpoch), "connection",
            new(fp, "Mouse", LogitechDpi, 800, 1600), LogitechDpi);
    }

    [Fact]
    public void NoFileMeansNoGrant() => Assert.Empty(Store.Load());

    [Fact]
    public void IndependentRoundTripKeepsDeviceLocksAndNumericRecovery()
    {
        var safety = new StatePersistence(dir.FullName);
        Assert.True(safety.TryRecord(new("mouse", CapabilityId.Dpi)));
        var path = Path.Combine(dir.FullName, "state.json");
        var before = File.ReadAllBytes(path);
        Store.Save(Record());
        var restored = Assert.Single(Store.Load());
        Assert.Equal(Record().Change, restored.Change);
        Assert.Equal(LogitechDpi, restored.Fault);
        Assert.Equal(Record().Consent!.Fingerprint, restored.Consent!.Fingerprint);
        Assert.Equal(DateTimeOffset.UnixEpoch, restored.Consent.GrantedAtUtc);
        Assert.Equal(LogitechDpi, Assert.Single(restored.Consent.Operations));
        Store.Save(restored with { Consent = null, Change = null });
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Single(safety.LoadLocks()!);
    }

    [Fact]
    public void UpdatingOneMousePreservesAnother()
    {
        Store.Save(Record("a"));
        Store.Save(Record("b"));
        Store.Save(Record("a") with { Consent = null });
        var state = Store.Load().ToDictionary(r => r.DeviceId);
        Assert.Null(state["a"].Consent);
        Assert.NotNull(state["b"].Consent);
        Assert.Equal(2, state.Count);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("broken")]
    [InlineData("""{"Version":2,"Records":[]}""")]
    [InlineData("""{"Version":1,"Records":[null]}""")]
    [InlineData("""{"Version":1,"Records":[],"allowAll":true}""")]
    public void CorruptOrUnknownDataCannotBeOverwritten(string data)
    {
        File.WriteAllText(FilePath, data);
        Assert.ThrowsAny<Exception>(() => Store.Load());
        Assert.ThrowsAny<Exception>(() => Store.Save(Record()));
        Assert.Equal(data, File.ReadAllText(FilePath));
    }

    [Theory]
    [InlineData("id")]
    [InlineData("connection")]
    [InlineData("hash")]
    [InlineData("version")]
    [InlineData("same")]
    [InlineData("operation")]
    [InlineData("empty")]
    public void InvalidConsentNeverReplacesLastValidEntry(string field)
    {
        var r = Record();
        Store.Save(r);
        var grant = r.Consent!;
        var invalid = field switch
        {
            "id" => r with { DeviceId = "other" },
            "connection" => r with { Connection = null },
            "hash" => r with { Consent = grant with { Fingerprint = grant.Fingerprint with { DeviceIdentityHash = "" } } },
            "version" => r with { Consent = grant with { Fingerprint = grant.Fingerprint with { FirmwareVersion = "" } } },
            "same" => r with { Change = r.Change! with { Previous = 1600 } },
            "operation" => r with { Consent = grant with { Operations = [(ExperimentalOperation)99] } },
            _ => r with { Consent = grant with { Operations = [] } }
        };
        Assert.Throws<InvalidDataException>(() => Store.Save(invalid));
        Assert.Equal(r.Change, Assert.Single(Store.Load()).Change);
    }

    [Fact]
    public void RelativeDirectoryRejected() =>
        Assert.Throws<ArgumentException>(() => new ExperimentalConsentStore("relative"));

    public void Dispose() => dir.Delete(recursive: true);
}
