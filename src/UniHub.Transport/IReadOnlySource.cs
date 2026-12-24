using UniHub.Shared;

namespace UniHub.Transport;

public interface IReadOnlySource<out T> where T : Capability
{
    T Read();
}
