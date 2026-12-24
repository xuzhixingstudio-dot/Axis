using System.Collections.Immutable;

namespace UniHub.Shared;

public readonly record struct ReadbackLock(string Device, CapabilityId Capability, byte? Code = null);

public interface IReadbackLockStore
{
    // Null means the ledger could not be verified. Reject all writes.
    ImmutableHashSet<ReadbackLock>? LoadLocks();
    bool TryClear(ReadbackLock failure) => false;
    bool TryRecord(ReadbackLock failure);
}
