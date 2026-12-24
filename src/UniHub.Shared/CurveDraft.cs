namespace UniHub.Shared;

public static class CurveDraft
{
    public static FanPoint Move(IReadOnlyList<FanPoint> nodes, int index, int celsius, int duty, int minimum)
    {
        var previous = index == 0 ? new FanPoint(29, minimum) : nodes[index - 1];
        var next = index == nodes.Count - 1 ? new FanPoint(91, 100) : nodes[index + 1];
        return new(Math.Clamp(celsius, previous.Celsius + 1, next.Celsius - 1),
            Math.Clamp(duty, Math.Max(minimum, previous.DutyPercent), next.DutyPercent));
    }
}
