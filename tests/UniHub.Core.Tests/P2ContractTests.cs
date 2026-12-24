using System.Collections.Immutable;
using System.Text.Json;
using UniHub.UI;

namespace UniHub.Core.Tests;

public sealed class P2ContractTests
{
    static T RoundTrip<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;

    [Fact]
    public void OldPreferencesAndDefaultsKeepAutomaticChecksOff()
    {
        const string old = """{"Language":"En","SetupDismissed":true}""";
        Assert.False(new UiSettings().AutoCheckUpdates);
        Assert.Equal(old, JsonSerializer.Serialize(new UiSettings(Language.En, true)));
        var settings = JsonSerializer.Deserialize<UiSettings>(old)!;
        Assert.Equal(Language.En, settings.Language);
        Assert.True(settings.SetupDismissed);
        Assert.False(settings.AutoCheckUpdates);
        Assert.True(RoundTrip(settings with { AutoCheckUpdates = true }).AutoCheckUpdates);
    }

    [Fact]
    public void UpdateStatusPreservesOptionalFields()
    {
        Assert.Equal(UpdateCheckState.Disabled, default(UpdateCheckState));
        var off = new UpdateCheckStatus(UpdateCheckState.Disabled, "1", null, null, null, null);
        Assert.Equal(off, RoundTrip(off));
        var available = new UpdateCheckStatus(UpdateCheckState.UpdateAvailable, "1", "2",
            "https://example.invalid/releases", DateTimeOffset.UnixEpoch, null);
        Assert.Equal(available, RoundTrip(available));
    }

    [Fact]
    public void ConsentIsScopedToTheFullFingerprintAndTwoOperations()
    {
        var operations = Enum.GetValues<ExperimentalOperation>().ToImmutableArray();
        Assert.Equal<ExperimentalOperation>([ExperimentalOperation.LogitechDpi, ExperimentalOperation.LogitechPollingRate], operations);
        var fingerprint = new ExperimentalDeviceFingerprint(1, 2, "hash-a", "fw", "app");
        Assert.NotEqual(fingerprint, fingerprint with { DeviceIdentityHash = "hash-b" });
        Assert.NotEqual(fingerprint, fingerprint with { FirmwareVersion = "fw2" });
        Assert.NotEqual(fingerprint, fingerprint with { AppVersion = "app2" });
        var record = new ExperimentalConsentRecord("mouse", fingerprint, operations, DateTimeOffset.UnixEpoch);
        var restored = RoundTrip(record);
        Assert.Equal(record.Fingerprint, restored.Fingerprint);
        Assert.Equal(record.GrantedAtUtc, restored.GrantedAtUtc);
        Assert.Equal(record.DeviceId, restored.DeviceId);
        Assert.Equal<ExperimentalOperation>(operations, restored.Operations);
    }

    [Fact]
    public void LegacyRepliesOmitExperimentalStateAndNewRepliesCarryIt()
    {
        var snapshot = new HubSnapshot(ImmutableDictionary<string, Device>.Empty, [], [], null, null, false, false, []);
        var reply = new Reply(Outcome.Applied, snapshot, []);
        Assert.DoesNotContain("ExperimentalDevices", JsonSerializer.Serialize(reply));
        Assert.Null(RoundTrip(reply).State.ExperimentalDevices);
        const ExperimentalOperation op = ExperimentalOperation.LogitechDpi;
        var pending = new ExperimentalPendingConfirm("mouse", op, "800", "1600", DateTimeOffset.UnixEpoch.AddSeconds(15));
        var notice = new ExperimentalRecoveryNotice("mouse", "Mouse", op, "800", "1600");
        var device = new ExperimentalDeviceState("mouse", true, true, false, false, false, null, [op], pending, null, null);
        var devices = ImmutableDictionary<string, ExperimentalDeviceState>.Empty.Add(device.DeviceId, device);
        var restored = RoundTrip(reply with { State = snapshot with { ExperimentalDevices = devices } });
        var state = restored.State.ExperimentalDevices!["mouse"];
        Assert.Equal(op, Assert.Single(state.AllowedOperations));
        Assert.Equal(pending, state.PendingConfirm);
        Assert.Null(state.RecoveryNotice);
        Assert.Equal(notice, RoundTrip(device with { PendingConfirm = null, RecoveryNotice = notice }).RecoveryNotice);
    }

    [Fact]
    public void ConcreteCommandsRoundTripWithoutChangingPipeDispatch()
    {
        const ExperimentalOperation op = ExperimentalOperation.LogitechPollingRate;
        var deadline = DateTimeOffset.UnixEpoch.AddSeconds(15);
        HubCommand[] commands = [
            new GrantExperimentalConsent("mouse", new(1, 2, "hash", "fw", "app"), [op]),
            new RevokeExperimentalConsent("mouse"), new ConfirmExperimentalChange("mouse", op, deadline),
            new RevertExperimentalChange("mouse", op, deadline), new RecoverExperimentalChange("mouse", op),
            new DismissExperimentalRecovery("mouse", op)
        ];
        foreach (var command in commands)
        {
            var type = command.GetType();
            var json = JsonSerializer.Serialize(command, type);
            Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize(json, type), type));
        }
    }
}
