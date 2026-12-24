using UniHub.Core.Setup;
using UniHub.Ipc;
using UniHub.Shared;

namespace UniHub.Host;

public partial class App
{
    static partial void AddBoardSetup(IBoardBenefitSource? source, ref IBoardSetup? setup, ref Func<DaemonServiceState>? state)
    {
        var board = BoardSetup.Create(source, token => new NamedPipeHubClient().PullAsync(token));
        setup = board;
        state = () => board.ServiceState;
    }
}
