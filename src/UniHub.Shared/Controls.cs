using System.Collections.Immutable;

namespace UniHub.Shared;

public enum Primitive { NumberRange, Toggle, Segmented, EnumSelect, ColorSwatch, ReadonlyGauge }
public abstract record ControlValue;
public sealed record NumberValue(decimal Value) : ControlValue;
public sealed record ToggleValue(bool Value) : ControlValue;
public sealed record ChoiceValue(string Value) : ControlValue;
public sealed record ColorValue(uint Rgb) : ControlValue;

public sealed record Control(string OperationId, string Label, Primitive Kind, ControlValue Value,
    RangeSpec? Range = null, ImmutableArray<string> Options = default);
public sealed record DeclarativeControls(ImmutableArray<Control> Items) : Capability(CapabilityId.DeclarativeControls);
public sealed record SetControl(string OperationId, ControlValue Value) : Patch(CapabilityId.DeclarativeControls);
