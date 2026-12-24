using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using UniHub.Shared;

namespace UniHub.Core;

// The host supplies a private, local state directory, never an IPC-supplied path.
// Keep different authorities (e.g. mock and live) in separate directories.
public sealed class StatePersistence : IReadbackLockStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter<CapabilityId>(allowIntegerValues: false) }
    };
    private readonly string directory;
    private readonly string file;

    public StatePersistence(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        if (!Path.IsPathFullyQualified(directory) || directory.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal))
            throw new ArgumentException("Expected a local absolute directory.", nameof(directory));
        var parts = directory[Path.GetPathRoot(directory)!.Length..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p.EndsWith('.') || p.EndsWith(' ') ||
            p.Contains(':') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new ArgumentException("Invalid state directory.", nameof(directory));
        this.directory = Path.GetFullPath(directory);
        file = Path.Combine(this.directory, "state.json");
    }

    public (PersistedState State, string? Diagnostic) Load()
    {
        try { return (Read(), null); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return (new() { RequiresVerification = true }, $"Safety state unavailable. Writes locked. {ex.Message}");
        }
    }

    public ImmutableHashSet<ReadbackLock>? LoadLocks()
    {
        var (state, _) = Load();
        if (state.RequiresVerification) return null;
        return [.. state.DegradedCapabilities.Select(k => new ReadbackLock(k.DeviceId, k.Capability)),
                .. state.DegradedVcps.Select(k => new ReadbackLock(k.DeviceId, CapabilityId.DisplayDdc, k.Code))];
    }

    public bool TryClear(ReadbackLock failure) => TryUpdate(s => failure.Code is byte code
        ? s with { DegradedVcps = s.DegradedVcps.Remove(new(failure.Device, code)) }
        : s with { DegradedCapabilities = s.DegradedCapabilities.Remove(new(failure.Device, failure.Capability)) });

    public bool TryRecord(ReadbackLock failure) => TryUpdate(s => failure.Code is byte code
        ? s with { DegradedVcps = s.DegradedVcps.Add(new(failure.Device, code)) }
        : s with { DegradedCapabilities = s.DegradedCapabilities.Add(new(failure.Device, failure.Capability)) });

    public bool TrySaveTheme(string theme) => TryUpdate(s => s with { Theme = theme });

    public bool TrySavePosition(FloatingHudPosition position) =>
        TryUpdate(s => s with { FloatingHudPosition = position });

    private bool TryUpdate(Func<PersistedState, PersistedState> change)
    {
        try { Update(change); return true; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            System.Diagnostics.Trace.TraceError("Cannot persist UniHub state: {0}", ex.Message);
            return false;
        }
    }

    private PersistedState Read()
    {
        CheckPath();
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var state = JsonSerializer.Deserialize<PersistedState>(stream, Json);
            Validate(state);
            return state!;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new();
        }
    }

    private static void Validate(PersistedState? state)
    {
        if (state is not { Version: 1, RequiresVerification: false, DegradedCapabilities: not null,
                DegradedVcps: not null, BaselineOverrides: not null } ||
            state.DegradedCapabilities.Any(k => string.IsNullOrWhiteSpace(k.DeviceId) || !Enum.IsDefined(k.Capability)) ||
            state.DegradedVcps.Any(k => string.IsNullOrWhiteSpace(k.DeviceId)) ||
            state.BaselineOverrides.Any(kv => string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null))
            throw new InvalidDataException("Invalid safety state.");
    }

    public PersistedState Save(PersistedState state)
    {
        Validate(state);
        return Update(previous => state with
        {
            DegradedCapabilities = previous.DegradedCapabilities.Union(state.DegradedCapabilities),
            DegradedVcps = previous.DegradedVcps.Union(state.DegradedVcps),
            FirstBaselineSummary = previous.FirstBaselineSummary ?? state.FirstBaselineSummary
        });
    }

    // Only the owner of the independent readback can attest to successful verification.
    public PersistedState ResetAfterVerification(CapabilityLock key) =>
        Update(s => s with { DegradedCapabilities = s.DegradedCapabilities.Remove(key) });

    public PersistedState ResetAfterVerification(VcpLock key) =>
        Update(s => s with { DegradedVcps = s.DegradedVcps.Remove(key) });

    private PersistedState Update(Func<PersistedState, PersistedState> change)
    {
        CheckPath();
        Directory.CreateDirectory(directory);
        CheckPath();
        // Serialize read/merge/replace across writers. A busy writer fails explicitly.
        var guard = Path.Combine(directory, "state.lock");
        RejectLink(guard);
        using var exclusive = new FileStream(guard, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var next = change(Read()); // Never silently overwrite a damaged safety ledger.
        Validate(next);
        var temp = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(output, next, Json);
                output.Flush(flushToDisk: true);
            }
            CheckPath();
            RejectLink(temp);
            File.Move(temp, file, overwrite: true);
            created = false;
            return next;
        }
        finally
        {
            if (created)
            {
                CheckPath();
                RejectLink(temp);
                File.Delete(temp);
            }
        }
    }

    private void CheckPath()
    {
        var chain = new Stack<string>();
        for (var dir = new DirectoryInfo(directory); dir != null; dir = dir.Parent) chain.Push(dir.FullName);
        foreach (var ancestor in chain) RejectLink(ancestor);
        RejectLink(file);
    }

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Reparse points are prohibited in the state path.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}
