using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using UniHub.UI;

namespace UniHub.Core.Tests;

// The consoles build commands with these rules. Every one is also replayed against the sandbox engine.
public sealed class ProfessionalConsoleTests : IDisposable
{
    readonly MockHubClient client = new();
    public void Dispose() => client.Dispose();

    HubSnapshot State => client.PullAsync().Result;
    Device Owner<T>() where T : Capability => State.Devices.Values.First(d => d.Find<T>() != null);
    T Get<T>() where T : Capability => Owner<T>().Find<T>()!;
    void Apply<T>(params IEnumerable<Patch> patches) where T : Capability
    {
        foreach (var patch in patches) Assert.Equal(Outcome.Applied, client.ExecuteAsync(new Write(Owner<T>().Id, patch)).Result.Outcome);
    }
    KeyboardMatrix Matrix => Get<KeyboardMatrix>();
    ImmutableHashSet<ushort> Ids(params string[] labels) => [.. Matrix.Keys.Where(k => labels.Contains(k.Label)).Select(k => k.KeyId)];

    [Fact]
    public void SelectionClicksExtendsAndAddressesTheWholeBoardWhenEmpty()
    {
        var w = Ids("W").Single();
        var a = Ids("A").Single();
        Assert.Equal(83, Matrix.Keys.Length);
        Assert.Equal(["A", "D", "S", "W"], KeyMatrix.Targets(Matrix, KeyMatrix.Wasd(Matrix)).Select(k => k.Label).Order());
        var one = KeyMatrix.Click([], w, false);
        Assert.Equal([w], one);
        Assert.Empty(KeyMatrix.Click(one, w, false));
        Assert.Equal([a], KeyMatrix.Click(one, a, false));
        var both = KeyMatrix.Click(one, a, true);
        Assert.True(both.SetEquals([w, a]));
        Assert.Equal([w], KeyMatrix.Click(both, a, true));
        Assert.Equal(83, KeyMatrix.Targets(Matrix, []).Length);
    }

    [Fact]
    public void ActuationWritesOnlyChangedKeysAndMarksThem()
    {
        var keys = KeyMatrix.Targets(Matrix, KeyMatrix.Wasd(Matrix));
        Assert.Empty(KeyMatrix.Actuation(keys, 1.40m));
        Assert.Null(KeyMatrix.CheckActuation(keys, .73m));
        Assert.NotNull(KeyMatrix.CheckActuation(keys, .20m)); // not below the 0.20 mm top dead zone
        Assert.NotNull(KeyMatrix.CheckActuation(keys, 3.31m)); // 3.50 minus the bottom dead zone
        Assert.NotNull(KeyMatrix.CheckActuation(keys, 3.51m));
        var patches = KeyMatrix.Actuation(keys, .73m);
        Assert.Equal(4, patches.Length);
        Assert.All(patches, p => Assert.True(((MatrixEdit)p).Confirmed));
        Apply<KeyboardMatrix>(patches);
        var common = KeyMatrix.CommonActuation(Matrix.Keys);
        Assert.Equal(1.40m, common);
        Assert.Equal(4, Matrix.Keys.Count(k => KeyMatrix.Marks(k, common).OwnActuation));
        Assert.Equal(new KeyReading(1.40m, true), KeyMatrix.Read(Matrix.Keys, k => k.ActuationMm));
        Assert.Equal(new KeyReading(.73m, false), KeyMatrix.Read(KeyMatrix.Targets(Matrix, Ids("W", "A")), k => k.ActuationMm));
    }

    [Fact]
    public void DeadzoneFollowsTheHardwareStepAndKeepsUneditedSides()
    {
        var key = KeyMatrix.Targets(Matrix, Ids("Q"));
        var patch = Assert.IsType<SetKeyDeadzone>(Assert.Single(KeyMatrix.Deadzone(key, .31m, null)));
        Assert.Equal((.3m, .2m), (patch.TopMm, patch.BottomMm));
        Assert.Empty(KeyMatrix.Deadzone(key, .2m, .2m));
        Assert.NotNull(KeyMatrix.CheckDeadzone(key, .6m, null));
        Apply<KeyboardMatrix>(KeyMatrix.Actuation(key, .30m));
        Assert.NotNull(KeyMatrix.CheckDeadzone(KeyMatrix.Targets(Matrix, Ids("Q")), .3m, null));
        Assert.Null(KeyMatrix.CheckDeadzone(KeyMatrix.Targets(Matrix, Ids("Q")), .2m, .5m));
    }

    [Fact]
    public void SharedRapidSensitivityNeverSendsTwoDifferentValues()
    {
        var keys = KeyMatrix.Targets(Matrix, KeyMatrix.Wasd(Matrix));
        var shared = Assert.IsType<SetKeyRapidTrigger>(KeyMatrix.Rapid(keys, true, null, false, .30m, .80m)[0]);
        Assert.Equal((.30m, .30m, false), (shared.PressMm, shared.ReleaseMm, shared.Independent));
        var split = KeyMatrix.Rapid(keys, true, null, true, .30m, .80m);
        Apply<KeyboardMatrix>(split);
        Assert.All(KeyMatrix.Targets(Matrix, KeyMatrix.Wasd(Matrix)), k => Assert.Equal((.30m, .80m, true), (k.RapidPressMm, k.RapidReleaseMm, k.Independent)));
        // Changing one field of a mixed selection keeps what the other keys store.
        var mixed = KeyMatrix.Rapid(KeyMatrix.Targets(Matrix, Ids("W", "E")), null, null, null, null, null);
        Assert.Empty(mixed);
        var off = KeyMatrix.Rapid(KeyMatrix.Targets(Matrix, Ids("W", "E")), false, null, null, null, null).Cast<SetKeyRapidTrigger>().ToDictionary(p => p.KeyId);
        Assert.Equal((.30m, .80m), (off[Ids("W").Single()].PressMm, off[Ids("W").Single()].ReleaseMm));
        Assert.Equal((.15m, .15m), (off[Ids("E").Single()].PressMm, off[Ids("E").Single()].ReleaseMm));
    }

    [Fact]
    public void BindingTargetsCoverEveryKeyButTheLayerKeyAndNameTwins()
    {
        var groups = KeyMatrix.TargetGroups(Matrix);
        var targets = groups.SelectMany(g => g.Items).ToArray();
        Assert.Equal(82 + 3, targets.Length);
        Assert.Equal(targets.Length, targets.Select(t => t.Code).Distinct().Count());
        Assert.Equal(targets.Length, targets.Select(t => t.Name).Distinct().Count());
        Assert.DoesNotContain(targets, t => t.Name == "Fn");
        Assert.Equal(26, groups.Single(g => g.Group == "字母").Items.Length);
        Assert.Equal(12, groups.Single(g => g.Group == "功能键").Items.Length);
        Assert.Contains(targets, t => t.Name == "左 Shift");
        Assert.Contains(targets, t => t.Name == "右 Ctrl" || t.Name == "Ctrl");
        Assert.Equal("滚轮上", KeyMatrix.TargetName(Matrix, 488));
        Assert.Equal("高级映射", KeyMatrix.TargetName(Matrix, null));
        Assert.Equal("专用功能 9999", KeyMatrix.TargetName(Matrix, 9999));

        var caps = Ids("Caps").Single();
        Apply<KeyboardMatrix>(new SetKeyBinding(caps, false, Ids("Esc").Single(), true));
        Assert.True(KeyMatrix.Marks(Matrix.Keys.Single(k => k.KeyId == caps), 1.40m).Remapped);
        Assert.Single(Matrix.Keys, k => KeyMatrix.Marks(k, 1.40m).Remapped);
        Assert.Equal("Caps  普通层改为 Esc", ConsoleLabels.Edit(new SetKeyBinding(caps, false, Ids("Esc").Single()), Matrix));
    }

    [Fact]
    public void PanelModesProtectTheActiveAndTheLastEnabledOne()
    {
        Assert.Equal(4, KeyMatrix.TouchModes(Matrix.TouchBar));
        Assert.Equal(3, KeyMatrix.LeverModes(Matrix.SideLever));
        Assert.Equal(2, KeyMatrix.LeverModes(new(0, 1)));
        Assert.False(KeyMatrix.CanToggle(0b1111, 0, 0));
        Assert.True(KeyMatrix.CanToggle(0b1111, 0, 3));
        Assert.False(KeyMatrix.CanToggle(0b0010, 0, 1));
        Assert.True(KeyMatrix.CanToggle(0b0010, 1, 2)); // a disabled mode can always be enabled
        Apply<KeyboardMatrix>(new SetTouchBar(3, false, Confirmed: true), new SetTouchBar(2, Confirmed: true), new SetSideLever(0, Confirmed: true),
            new SetTouchBar(2, Gesture: Swipe.Forward, Target: 488, Confirmed: true));
        Assert.Equal((2, 0b0111, 488), (Matrix.TouchBar.Mode, Matrix.TouchBar.EnabledMask, Matrix.TouchBar.SwipeBindings[Swipe.Forward]));
    }

    [Fact]
    public void AllTenEffectsAcceptEveryOfferedSpeed()
    {
        Assert.Equal(Enum.GetValues<KeyboardEffect>().Order(), ConsoleLabels.Effects.Order());
        Assert.Equal(10, ConsoleLabels.Effects.Select(ConsoleLabels.Effect).Distinct().Count());
        foreach (var bank in Matrix.Effects)
        {
            var speeds = KeyMatrix.Speeds(bank);
            Assert.Equal(bank.Effect == KeyboardEffect.Static, speeds.IsEmpty);
            Assert.DoesNotContain(speeds, s => s.Code == 255);
            Assert.Equal(speeds.Select(s => s.Code).OrderDescending(), speeds.Select(s => s.Code)); // slow first
            Apply<KeyboardMatrix>(speeds.Select(s => new SetKeyboardEffect(bank.Effect, Speed: s.Code, Confirmed: true)));
        }
        Assert.Equal(3, Matrix.Effects.Count(KeyMatrix.HasDirection));
        Assert.False(KeyMatrix.HasDirection(Matrix.Effects.Single(b => b.Effect == KeyboardEffect.Rainbow) with { Direction = 255 }));
    }

    [Fact]
    public void DisplayControlsUseTypedCommandsAndReportedChoices()
    {
        var ddc = Get<DisplayDdc>();
        Assert.IsType<SetDisplayPicturePreset>(DisplayMenu.Command(DisplayMenu.Preset, 1));
        Assert.IsType<SetDisplayTuning>(DisplayMenu.Command((byte)DisplayTuning.BlackEqualizer, 3));
        Assert.IsType<SetVcp>(DisplayMenu.Command(DisplayMenu.Brightness, 40));
        Assert.Equal(8, ConsoleLabels.Presets.Length);
        Apply<DisplayDdc>(ConsoleLabels.Presets.Select(p => new SetDisplayPicturePreset(p)));
        DisplayTuning[] switches = [DisplayTuning.LowLatency, DisplayTuning.RefreshCounter, DisplayTuning.ScreenSaver];
        Assert.All(switches, f => Assert.Equal(["关", "开"], DisplayMenu.Options(ddc, (byte)f).Select(o => o.Label)));
        foreach (var field in Enum.GetValues<DisplayTuning>())
        {
            Assert.True(ddc.Items.ContainsKey((byte)field), field.ToString());
            Apply<DisplayDdc>(DisplayMenu.Options(ddc, (byte)field).Select(o => DisplayMenu.Command((byte)field, o.Value)));
        }
        Assert.Equal(9, DisplayMenu.Options(ddc, (byte)DisplayTuning.Crosshair).Length);
        Assert.Empty(DisplayMenu.Options(ddc, DisplayMenu.Brightness));
        var reported = ddc with { Choices = ImmutableDictionary<byte, ImmutableDictionary<int, string>>.Empty
            .Add(DisplayMenu.Temperature, new Dictionary<int, string> { [3] = "暖", [10] = "冷" }.ToImmutableDictionary()) };
        Assert.Equal(new[] { "3 暖", "10 冷" }, DisplayMenu.Options(reported, DisplayMenu.Temperature).Select(o => $"{o.Value} {o.Label}"));
        Assert.Equal(21, Enum.GetValues<DisplayTuning>().Select(DisplayMenu.Name).Distinct().Count());
    }

    [Fact]
    public async Task SizePreviewAnswersThroughItsOwnCommands()
    {
        var id = Owner<DisplayDdc>().Id;
        Apply<DisplayDdc>(new SetDisplaySizeMode(true));
        Assert.Equal(id, State.SizePreviewDevice);
        Assert.NotNull(State.DisplayConfirmationDeadline);
        Assert.Equal(Outcome.Applied, (await client.ExecuteAsync(new RevertDisplaySizeMode())).Outcome);
        Assert.Equal(0, Get<DisplayDdc>().Items[DisplayMenu.Size].Value);
        Apply<DisplayDdc>(new SetDisplaySizeMode(true));
        Assert.Equal(Outcome.Applied, (await client.ExecuteAsync(new ConfirmDisplaySizeMode())).Outcome);
        Assert.Equal(1, Get<DisplayDdc>().Items[DisplayMenu.Size].Value);
        Assert.Null(State.DisplayConfirmationDeadline);
    }

    [Fact]
    public void SensitivityCurvesStayWithinTheDriverContract()
    {
        foreach (var style in Enum.GetValues<SensitivityStyle>()) Assert.True(PointerTuning.Valid(PointerTuning.Shape(style)));
        var nodes = PointerTuning.Nodes(Get<PointerPro>().Sensitivity);
        Assert.Equal(3, nodes.Length);
        Assert.Equal(0, PointerTuning.Move(nodes, 0, 40, 2)[0].Offset);
        Assert.Equal(nodes[0].Offset + 2, PointerTuning.Move(nodes, 1, -50, 1)[1].Offset);
        Assert.Equal(nodes[2].Offset - 2, PointerTuning.Move(nodes, 1, 999, 99)[1].Offset);
        Assert.Equal(6, PointerTuning.Move(nodes, 1, 50, 99)[1].Speed);
        var five = PointerTuning.Add(PointerTuning.Add(nodes));
        Assert.Equal(5, PointerTuning.Add(five).Length);
        Assert.True(PointerTuning.Valid(five));
        Assert.Equal(3, PointerTuning.Remove(PointerTuning.Remove(PointerTuning.Remove(five))).Length);
        Assert.All(five, n => Assert.Equal(n.Speed, PointerTuning.Speed(five, n.Offset), 6));
        // Shape preserving: a rising curve never dips between nodes.
        var rising = Enumerable.Range(0, 101).Select(x => PointerTuning.Speed(PointerTuning.Shape(SensitivityStyle.Natural), x)).ToArray();
        Assert.All(rising.Zip(rising.Skip(1)), p => Assert.True(p.Second >= p.First - 1e-9));

        var stored = Get<PointerPro>().Sensitivity!;
        Assert.Empty(PointerTuning.Request(stored, SensitivityStyle.Natural, nodes).Samples);
        Assert.Empty(PointerTuning.Request(stored, SensitivityStyle.Natural, nodes).Nodes);
        var off = PointerTuning.Off(stored);
        Assert.Equal((false, stored.Mode, 0), (off.Enabled, off.Mode, off.Samples.Length));
        Apply<PointerPro>(new SetPointerSensitivity(PointerTuning.Request(stored, SensitivityStyle.Custom, five)),
            new SetPointerSensitivity(PointerTuning.Request(stored, SensitivityStyle.Jump, five)), new SetPointerSensitivity(PointerTuning.Off(stored)));

        // A 250-point read-back turns into nodes that end where the curve stops changing.
        var sampled = new SensitivityCurve(true, SensitivityStyle.Custom, [.. Enumerable.Range(0, 250).Select(i => i < 100 ? 1 + i / 200f : 1.5f)]);
        var reduced = PointerTuning.Nodes(sampled);
        Assert.True(PointerTuning.Valid(reduced));
        Assert.InRange(reduced[^1].Offset, 98, 101);
        Assert.Equal(1.5, reduced[^1].Speed, 2);
    }

    [Fact]
    public void TrackingKeepsLandingBelowLift()
    {
        var t = Get<PointerPro>().Tracking!;
        Assert.Equal((4, 3), Pair(PointerTuning.Lift(t with { Landing = 11 }, 4)));
        Assert.Equal((2, 1), Pair(PointerTuning.Lift(t, 0)));
        Assert.Equal((26, 25), Pair(PointerTuning.Landing(t, 99)));
        Assert.Equal(t with { Enabled = false }, PointerTuning.Enable(t, false));
        Apply<PointerPro>(Enumerable.Range(2, 25).SelectMany(n => new Patch[]
            { new SetPointerTracking(PointerTuning.Lift(t, n)), new SetPointerTracking(PointerTuning.Landing(t, n - 1)) }));
        static (int, int) Pair(SensorTracking x) => (x.Lift, x.Landing);
    }

    [Fact]
    public void PointerBindingsRejectWhatTheMouseCannotStore()
    {
        Assert.Equal(8, ConsoleLabels.Buttons.Distinct().Count());
        Assert.Equal(16, Get<PointerPro>().Buttons.Length);
        Assert.NotNull(PointerTuning.CheckBinding(new(PointerButton.Left, false, ButtonAction.Disabled)));
        Assert.Null(PointerTuning.CheckBinding(new(PointerButton.Left, true, ButtonAction.Disabled)));
        Assert.NotNull(PointerTuning.CheckBinding(new(PointerButton.Back, true, ButtonAction.HyperShift)));
        Assert.Null(PointerTuning.CheckBinding(new(PointerButton.Back, false, ButtonAction.HyperShift)));
        Assert.NotNull(PointerTuning.CheckBinding(new(PointerButton.Back, false, ButtonAction.Key, 3)));
        Assert.NotNull(PointerTuning.CheckBinding(new(PointerButton.Back, false, ButtonAction.DpiClutch, 400, 99)));
        Assert.All(PointerTuning.Keys, k => Assert.InRange(k.Code, 4, 0x73));
        foreach (var list in new[] { PointerTuning.Keys, PointerTuning.Mouse, PointerTuning.Media })
        {
            Assert.Equal(list.Length, list.Select(k => k.Code).Distinct().Count());
            Assert.Equal(list.Length, list.Select(k => k.Name).Distinct().Count());
        }
        Assert.Equal("F13", PointerTuning.Keys.Single(k => k.Code == 0x68).Name);
        Assert.Equal("播放 / 暂停", PointerTuning.Describe(new(PointerButton.Back, false, ButtonAction.Media, 0xCD)));
        Assert.Equal("临时 400 × 800 DPI", PointerTuning.Describe(new(PointerButton.Back, false, ButtonAction.DpiClutch, 400, 800)));
        Apply<PointerPro>(new SetPointerButton(new(PointerButton.Back, true, ButtonAction.Key, 0x68)));
    }

    [Fact]
    public void ShortcutEditorPreservesAllEightBitsAndAllowsMovingPrimaryClick()
    {
        var target = new PointerBinding(PointerButton.Left, false, ButtonAction.Key, 22, Modifiers: (KeyModifiers)255);
        Assert.NotNull(PointerTuning.CheckBinding(target, Get<PointerPro>()));
        Apply<PointerPro>(new SetPointerButton(new(PointerButton.Back, false, ButtonAction.Mouse, 1)));
        Assert.Null(PointerTuning.CheckBinding(target, Get<PointerPro>()));
        Apply<PointerPro>(new SetPointerButton(target));
        var pro = Get<PointerPro>();
        Assert.Contains(target, pro.Buttons);
        Assert.NotNull(PointerTuning.CheckBinding(target with { Button = PointerButton.Back }, pro));
        Assert.NotNull(PointerTuning.CheckBinding(target with { Action = ButtonAction.Media, Code = 0xCD }, pro));
        var choices = PointerTuning.Choices(ButtonAction.Key);
        Assert.Equal(Enumerable.Range(4, 252), choices.Select(c => c.Code));
        Assert.Equal(choices.Length, choices.Select(c => c.Name).Distinct().Count());
        Assert.Equal(8, PointerTuning.Modifiers().Select(m => m.Name).Distinct().Count());
        for (int mask = 0; mask < 256; mask++)
        {
            var key = target with { Modifiers = (KeyModifiers)mask };
            var names = PointerTuning.Modifiers().Where(m => (mask & (int)m.Bit) != 0).Select(m => m.Name);
            Assert.Equal(string.Join(" + ", names.Append("S")), PointerTuning.Describe(key));
        }
        Assert.Equal("Tab", PointerTuning.Describe(target with { Code = 43, Modifiers = KeyModifiers.None }));
    }

    [Fact]
    public void SmartPollingExplainsWhyItCannotStart()
    {
        var settings = Get<PointerPro>().Polling;
        Assert.Null(PointerTuning.CheckPolling(settings, 1000));
        Assert.Contains("1000", PointerTuning.CheckPolling(settings, 8000));
        Assert.NotNull(PointerTuning.CheckPolling(settings, null));
        Assert.NotNull(PointerTuning.CheckPolling(new(false, 8000, 1000), 8000));
    }

    [Theory]
    [InlineData("NeedsCapture", false)]
    [InlineData("NotAdvertised", false)]
    [InlineData(null, false)]
    [InlineData("LocalOnly", true)]
    [InlineData("WebCodec", true)]
    [InlineData("ReferenceRoundTrip", true)]
    [InlineData("ReferenceRead", true)]
    public void UnprovenProtocolsAreNeverPresentedAsUsable(string? state, bool usable)
    {
        var (text, ok) = ConsoleLabels.Evidence(state);
        Assert.Equal(usable, ok);
        Assert.DoesNotMatch("[A-Za-z]{4,}", text);
    }

    [Fact]
    public void UnchangedPullsCompareEqualAfterEveryCollectionIsRebuilt()
    {
        var types = new HashSet<Type>();
        foreach (var value in State.Devices.Values.SelectMany(d => d.Capabilities.Values).Select(s => s.Value))
        {
            // A pipe or adapter pull deserializes new collections with the same content.
            Capability? copy = value switch
            {
                KeyboardMatrix m => m with { Keys = [.. m.Keys], Effects = [.. m.Effects.Select(e => e with { Speeds = [.. e.Speeds] })],
                    TouchBar = m.TouchBar with { SwipeBindings = m.TouchBar.SwipeBindings.ToDictionary().ToImmutableDictionary() } },
                PointerPro p => p with { Buttons = [.. p.Buttons.Reverse()], Evidence = p.Evidence.ToDictionary().ToImmutableDictionary(),
                    Sensitivity = p.Sensitivity! with { Samples = [.. p.Sensitivity.Samples], Nodes = [.. p.Sensitivity.Nodes] } },
                GameAudio a => a with { Frequencies = [.. a.Frequencies], Presets = [.. a.Presets.Select(Copy)], Selected = Copy(a.Selected),
                    Rules = [.. a.Rules.Select(r => r with { Profile = r.Profile == null ? null : Copy(r.Profile) })] },
                Lighting { Memory: { } ram } l => l with { Memory = ram with { Modules = [.. ram.Modules] } },
                DeckControls k => k with { Bindings = [.. k.Bindings] },
                HidSummary h => h with { Collections = [.. h.Collections] },
                DisplayNetworkControl tv => tv with { Inputs = [.. tv.Inputs] },
                _ => null
            };
            if (copy == null) continue;
            Assert.NotEqual(value, copy);
            Assert.True(CapabilityEquality.Same(value, copy), value.Id.ToString());
            types.Add(value.GetType());
        }
        Assert.Equal(7, types.Count);
        static EqProfile Copy(EqProfile p) => p with { Gains = [.. p.Gains] };
        var matrix = Matrix;
        Assert.False(CapabilityEquality.Same(matrix, matrix with { Keys = matrix.Keys.SetItem(0, matrix.Keys[0] with { ActuationMm = 1 }) }));
        Assert.Null(CapabilityEquality.Same(new Anc(AncMode.Off), new Anc(AncMode.Off)));
    }

    [Fact]
    public void DeckAndMemoryAndSoundCommandsRoundTrip()
    {
        Apply<DeckControls>(new SetDeckBinding(new(13, DeckOperation.RestoreAutoCooling)), new SetDeckBinding(new(0, DeckOperation.DarkRoom), true));
        Assert.Equal([(byte)13], Get<DeckControls>().Bindings.Select(b => b.Index));
        Apply<Lighting>(new SetMemoryLight(MemoryAction.Breathing, 0xA9C9FF, 1, 2), new SetMemoryLight(MemoryAction.ColorCycle, Speed: 4, Dimm: 3));
        Assert.Equal(["静态", "呼吸", "色彩循环", "静态"], Get<Lighting>().Memory!.Modules.Select(m => m.Mode));
        Assert.Equal(ConsoleLabels.Memory(MemoryAction.ColorCycle), Get<Lighting>().Memory!.Modules[2].Mode);
        var audio = Get<GameAudio>();
        Apply<GameAudio>(audio.Presets.Select(p => new SetEqProfile(p with { Compression = CompressionLevel.High })));
        Apply<GameAudio>(new SetEqProfile(audio.Selected with { Preset = EqPreset.Custom, Name = "自定义", Gains = audio.Selected.Gains.SetItem(3, 12) }), new ExportEqProfile());
        Apply<GameAudio>(new ImportEqProfile(Get<GameAudio>().ExportJson!));
        Assert.Equal(12, Get<GameAudio>().Selected.Gains[3]);
        Assert.Equal(["31.5", "1k", "16k"], new[] { 31.5m, 1000, 16000 }.Select(ConsoleLabels.Frequency));
    }

    [Theory]
    [InlineData("SharedRead", "正在监听按键")]
    [InlineData("SharedRead · 4 · Applied", "按键 4  ·  已执行")]
    [InlineData("SharedRead · 4 · Locked", "按键 4  ·  未执行")]
    [InlineData("VendorActive", "原厂软件正在运行，请退出后重新绑定")]
    [InlineData("BusyOrDenied", "接口暂时无法共享，请重新绑定")]
    [InlineData("未订阅", "未订阅")]
    public void DeckConnectionReadsAsPlainLanguage(string raw, string shown) => Assert.Equal(shown, ConsoleLabels.DeckState(raw));

    [Fact]
    public void DeskColorRespectsDevicePaletteAndPreservesZoneKeys()
    {
        var rgb = Get<Rgb>() with { Brightness = 0, Palette = [ThemePalette.MintRgb] };
        Assert.Null(Appearance.SolidColor(rgb, 0));
        Assert.Null(Appearance.SolidColor(rgb with { Palette = [] }, ThemePalette.MintRgb));
        var patch = Assert.IsType<SetRgb>(Appearance.SolidColor(rgb, ThemePalette.MintRgb));
        Assert.Equal(1, patch.Brightness);
        Assert.Equal(rgb.Colors.Keys.Order(), patch.Colors.Keys.Order());
        Assert.All(patch.Colors.Values, value => Assert.Equal(ThemePalette.MintRgb, value));
    }

    [Fact]
    public void DesktopCountsReportedZonesAndConnectedPeripheralsOnly()
    {
        var lighting = Get<Lighting>() with
        {
            SupportsEffects = true, Zones = "a|b|c|d",
            Status = "A · B / 静态 #10B981\nC / 熄灯 #000000",
            Memory = new(4, true, true, "彩虹", null)
        };
        var board = Owner<Lighting>() with { Category = DeviceCategory.System,
            Capabilities = ImmutableDictionary<CapabilityId, Slot>.Empty.Add(lighting.Id, new(lighting, Access.Read)) };
        var pointer = Owner<Dpi>();
        var keyboard = Owner<KeyboardMatrix>() with { Connected = false };
        Assert.Equal(("2 / 3 已亮", "4 条  ·  彩虹", "1 / 2 在线"), Appearance.DesktopStatus([board, pointer, keyboard]));
        foreach (var unavailable in new[] { board with { Connected = false }, board with { Handle = HandleState.Released },
            board with { Capabilities = board.Capabilities.SetItem(lighting.Id, new(lighting, Access.Read, Health.Degraded)) } })
            Assert.Equal(("待读取", "待读取", "未发现"), Appearance.DesktopStatus([unavailable]));
    }

    [Fact]
    public void InterfaceSourceNamesNoBrandAndNoBrowser()
    {
        static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
        var folder = Path.Combine(Here(), "../../src/UniHub.UI");
        var brand = new Regex(@"razer|\brog\b|\basus\b|\bsony\b|\bmsi\b|gigabyte|\baorus\b|viper|falchion|inzone|godlike|ulanzi|synapse|webos|genelec|neumann|\blg\b", RegexOptions.IgnoreCase);
        // Templates are interface source as well, wherever they are kept.
        var files = new[] { "*.cs", "*.xml", "*.xaml" }.SelectMany(p => Directory.GetFiles(folder, p, SearchOption.AllDirectories))
            .Where(f => !Regex.IsMatch(Path.GetRelativePath(folder, f), @"^(bin|obj)[\\/]")).ToArray();
        Assert.Contains(files, f => f.EndsWith("Controls.style.xml", StringComparison.Ordinal));
        foreach (var file in files)
            foreach (var line in File.ReadLines(file))
            {
                // The only exception: neutral aliases for two contract types whose names carry a product word.
                if (line.StartsWith("global using Set", StringComparison.Ordinal) || line.StartsWith("global using Save", StringComparison.Ordinal)) continue;
                Assert.False(brand.IsMatch(line), $"{Path.GetFileName(file)}: {line.Trim()}");
                Assert.DoesNotContain("WebView", line);
            }
    }
}
