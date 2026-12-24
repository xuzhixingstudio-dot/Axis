using UniHub.Shared;

namespace UniHub.Core;

// Operation identity, type and upper bounds are owned by the host, never by an adapter.
public static class ControlPolicy
{
    public const string DockLight = "dock.indicator";
    public const string Calibration = "surface.quality";
    public const string SleepLight = "lighting.sleep";
    public const string Brightness = "lighting.intensity";
    public const string Accent = "lighting.accent";
    public const string LightingMode = "lighting.mode";

    public static bool Approved(Control control) => control.OperationId switch
    {
        DockLight => Choices(control, Primitive.EnumSelect, ["off", "charging", "always"]),
        Calibration => Numeric(control, Primitive.ReadonlyGauge),
        SleepLight => control is { Kind: Primitive.Toggle, Value: ToggleValue },
        Brightness => Numeric(control, Primitive.NumberRange),
        Accent => control is { Kind: Primitive.ColorSwatch, Value: ColorValue { Rgb: <= 0xFFFFFF } },
        LightingMode => Choices(control, Primitive.Segmented, ["solid", "breathing"]),
        _ => false
    };

    private static bool Numeric(Control control, Primitive expected) =>
        control.Kind == expected && control.Value is NumberValue value &&
        control.Range is { Min: >= 0, Max: <= 100, Step: >= 1 } range &&
        range.Contains(value.Value) && decimal.IsInteger(value.Value);

    private static bool Choices(Control control, Primitive expected, string[] allowed) =>
        control.Kind == expected && control.Value is ChoiceValue choice && !control.Options.IsDefaultOrEmpty &&
        control.Options.All(allowed.Contains) && control.Options.Contains(choice.Value);

    public static bool Valid(DeclarativeControls controls) => !controls.Items.IsDefaultOrEmpty &&
        controls.Items.All(Approved) && controls.Items.DistinctBy(c => c.OperationId).Count() == controls.Items.Length;
}

// Sliding window, serialized with the write transaction. Failed readbacks also consume bus capacity.
internal sealed class ControlBudget(TimeProvider clock)
{
    private readonly Dictionary<string, Queue<(string Operation, long Timestamp)>> buses = [];

    public bool Admit(string device, string operation)
    {
        if (!buses.TryGetValue(device, out var bus)) buses[device] = bus = new();
        long now = clock.GetTimestamp();
        while (bus.TryPeek(out var first) && clock.GetElapsedTime(first.Timestamp, now) >= TimeSpan.FromSeconds(1))
            bus.Dequeue();
        if (bus.Count >= 6 || bus.Count(x => x.Operation == operation) >= 3) return false;
        bus.Enqueue((operation, now));
        return true;
    }
}
