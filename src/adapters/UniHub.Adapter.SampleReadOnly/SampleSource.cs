using UniHub.Shared;
using UniHub.Transport;

namespace UniHub.Adapter.SampleReadOnly;

public sealed class SampleSource : IReadOnlySource<Battery>
{
    public Battery Read() => new(72, false);
}
