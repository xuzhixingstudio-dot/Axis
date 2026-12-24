using UniHub.Shared;

namespace UniHub.Host;

public partial class App
{
    static partial void AddBoardBenefits(ref IBoardBenefitSource? source) =>
        source = new Adapter.PlatformSensors.BoardBenefitSource();
}
