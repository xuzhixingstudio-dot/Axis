using UniHub.Adapter.PointerHid;

namespace UniHub.Adapter.Peripherals.Tests;

public sealed partial class ViperSynapseParityTests
{
    private static readonly ButtonSlot Forward = new(ViperButton.Forward, ButtonLayer.Standard);
    private static readonly ButtonBinding SaveAs = new(BindingKind.Key, 0x16,
        Modifiers: KeyModifiers.LeftCtrl | KeyModifiers.LeftShift);

    [Fact]
    public void HostReadsAndVerifiesShortcutsOnAllEightBaseButtons()
    {
        var mouse = new Mouse();
        // The bottom button has a DPI cycle action, not a mouse click with code 96.
        mouse.ChangeButtonReply = r =>
        {
            if (r[10] == (byte)ViperButton.BottomDpi && r[12] == 1)
            { r[12] = 6; r[14] = 6; }
        };
        var reads = new Dictionary<string, Func<Device, Patch, Device>>();
        var host = Host.PeripheralReads.PointerBinding(reads, driver: mouse.Create());
        try
        {
            var device = host.Read(null);
            void WriteAndProject(Patch patch)
            {
                Assert.Equal(Outcome.Applied, host.Apply(patch));
                device = reads[host.Id](device, patch);
            }
            WriteAndProject(new RefreshPointerPro());
            Assert.Equal(8, device.OnboardMacroBank!.Slots.Length);
            Assert.False(device.OnboardMacroBank.Capabilities.Supported);
            Assert.True(device.OnboardMacroBank.Capabilities.SupportsComboOnly);
            Assert.Null(host.WriteMacroSlot);
            foreach (var button in Enum.GetValues<PointerButton>())
            {
                // Keep a second primary click while changing the physical left button.
                if (button == PointerButton.Left)
                    WriteAndProject(new SetPointerButton(new(PointerButton.Back, false, ButtonAction.Mouse, 1)));
                var target = new PointerBinding(button, false, ButtonAction.Key, 0x16, Modifiers: (KeyModifiers)255);
                mouse.Sent.Clear();
                WriteAndProject(new SetPointerButton(target));
                Assert.Contains(target, device.Find<PointerPro>()!.Buttons);
                Assert.Equal(1, mouse.Writes);
                var slot = Assert.Single(device.OnboardMacroBank!.Slots, s => s.AssignedTargets.Contains(button.ToString()));
                Assert.Equal(new ushort[] { 224,225,226,227,228,229,230,231,22,231,230,229,228,227,226,225,224 },
                    slot.Steps.Select(s => s.HidUsage));
                Assert.True(device.OnboardMacroBank.Capabilities.Accepts(slot.SlotIndex, slot.Steps, slot.RepeatMode));
                WriteAndProject(new RefreshPointerPro());
                Assert.Contains(target, device.Find<PointerPro>()!.Buttons);
                if (button == PointerButton.Left)
                    WriteAndProject(new SetPointerButton(new(PointerButton.Left, false, ButtonAction.Mouse, 1)));
            }
        }
        finally { host.Dispose(); }
    }

    [Fact]
    public void ComboCtrlShiftSMatchesTheEntireWindowsReport()
    {
        var expected = new byte[91];
        Convert.FromHexString("00001F0000000A020C01050002020316000000").CopyTo(expected, 0);
        expected[89] = 0x15;
        Assert.Equal(expected, ButtonCodec.Encode(Forward, SaveAs));
        Assert.Equal(SaveAs, ButtonCodec.Decode(Forward, expected[9..19]));
        Assert.Equal(Frame("001F0000000A028C01050000000000000000"), ButtonCodec.Query(Forward));
    }

    [Theory]
    [InlineData(KeyModifiers.LeftCtrl, 0x01)]
    [InlineData(KeyModifiers.LeftShift, 0x02)]
    [InlineData(KeyModifiers.LeftAlt, 0x04)]
    [InlineData(KeyModifiers.LeftWin, 0x08)]
    [InlineData(KeyModifiers.RightCtrl, 0x10)]
    [InlineData(KeyModifiers.RightShift, 0x20)]
    [InlineData(KeyModifiers.RightAlt, 0x40)]
    [InlineData(KeyModifiers.RightWin, 0x80)]
    [InlineData(KeyModifiers.LeftCtrl | KeyModifiers.RightShift | KeyModifiers.RightWin, 0xA1)]
    [InlineData(KeyModifiers.LeftAlt | KeyModifiers.RightAlt | KeyModifiers.RightCtrl, 0x54)]
    public void ComboModifiersHaveIndependentWireBits(KeyModifiers modifiers, byte expected)
    {
        var key = SaveAs with { Modifiers = modifiers };
        var data = ButtonCodec.Encode(Forward, key)[9..19];
        Assert.Equal(expected, data[5]);
        Assert.Equal(key, ButtonCodec.Decode(Forward, data));
    }

    [Fact]
    public void ComboAllMasksAndNonzeroUsagesRoundTrip()
    {
        for (int mask = 0; mask <= 255; mask++)
        for (int usage = 1; usage <= 255; usage++)
        {
            var key = new ButtonBinding(BindingKind.Key, usage, Modifiers: (KeyModifiers)mask);
            var frame = ButtonCodec.Encode(Forward, key);
            Assert.True(Codec.ValidFrame(frame));
            Assert.Equal(mask, frame[14]);
            Assert.Equal(usage, frame[15]);
            Assert.Equal(key, ButtonCodec.Decode(Forward, frame[9..19]));
        }
    }

    [Fact]
    public void ComboZeroMaskKeepsTheLegacySingleKey()
    {
        var single = new ButtonBinding(BindingKind.Key, 0x16);
        Assert.Equal(KeyModifiers.None, single.Modifiers);
        Assert.Equal(Frame("001F0000000A020C01050002020016000000"), ButtonCodec.Encode(Forward, single));
        Assert.Equal(single, ButtonCodec.Decode(Forward, Convert.FromHexString("01050002020016000000")));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(256)]
    public void ComboRejectsMissingOrTruncatedKey(int code) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ButtonCodec.Encode(Forward, SaveAs with { Code = code }));

    [Fact]
    public void ComboRejectsModifiersOnOtherActionsAndUnusedKeyFields()
    {
        foreach (var action in new ButtonBinding[] { new(BindingKind.Disabled), new(BindingKind.Mouse, 1),
            new(BindingKind.Media, 0xCD), new(BindingKind.DpiCycleUp), new(BindingKind.DpiClutch, 800, 800),
            new(BindingKind.HyperShift) })
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                ButtonCodec.Encode(Forward, action with { Modifiers = KeyModifiers.RightAlt }));
        Assert.Throws<ArgumentOutOfRangeException>(() => ButtonCodec.Encode(Forward, SaveAs with { Y = 1 }));
        Assert.Null(ButtonCodec.Decode(Forward, Convert.FromHexString("01050002020300000000")));
        Assert.Null(ButtonCodec.Decode(Forward, Convert.FromHexString("01050002020316000001")));
    }

    [Theory]
    [InlineData(false, ButtonLayer.Standard)]
    [InlineData(true, ButtonLayer.HyperShift)]
    public void ComboWriteChangesOnlyModifiersAndReadsTheSameSlot(bool wired, ButtonLayer layer)
    {
        var mouse = new Mouse();
        using var driver = mouse.Create(wired);
        driver.Pull();
        driver.ReadSynapse();
        var slot = Forward with { Layer = layer };
        Assert.Equal(Outcome.Applied, driver.WriteButton(slot, new(BindingKind.Key, 0x16)));
        var shown = driver.ReadSynapse()!;
        mouse.Sent.Clear();
        Assert.Equal(Outcome.Applied, driver.WriteButton(shown, slot, SaveAs));
        Assert.Equal(SaveAs, driver.LastEdit!.Buttons[slot]);
        var reports = mouse.Sent.Where(r => r[7] == 2).ToArray();
        Assert.Equal(new byte[] { 0x8C, 0x0C, 0x8C, 0x8C }, reports.Select(r => r[8]));
        Assert.All(reports.Where(r => r[8] == 0x8C), r => Assert.Equal(ButtonCodec.Query(slot), r));
        Assert.Equal(ButtonCodec.Encode(slot, SaveAs), reports[1]);
        Assert.Equal(SaveAs, driver.ReadSynapse()!.Buttons[slot]);
        Assert.Equal(Outcome.Locked, driver.WriteButton(shown, slot, new(BindingKind.Key, 0x16)));
        Assert.Equal(1, mouse.Writes);
    }

    [Theory]
    [InlineData(9, 2)]  // profile
    [InlineData(10, 4)] // button
    [InlineData(11, 1)] // layer
    [InlineData(12, 3)] // action
    [InlineData(13, 1)] // length
    [InlineData(14, 0)] // missing modifiers
    [InlineData(14, 0x30)] // opposite side
    [InlineData(15, 0x17)] // usage
    [InlineData(16, 1)]
    [InlineData(17, 1)]
    [InlineData(18, 1)]
    public void ComboFirstGetMismatchStopsEvenWhenFinalGetMatches(int offset, byte value)
    {
        var mouse = new Mouse();
        using var driver = mouse.Create();
        driver.Pull();
        driver.ReadSynapse();
        mouse.ChangeButtonReply = reply =>
        {
            if (mouse.Writes == 0) return;
            reply[offset] = value;
            mouse.ChangeButtonReply = null;
        };
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteButton(Forward, SaveAs));
        Assert.Equal(SaveAs, driver.LastEdit!.Buttons[Forward]);
        Assert.Equal(Outcome.Locked, driver.WriteButton(Forward, SaveAs));
        Assert.Equal(1, mouse.Writes);
    }

    [Fact]
    public void ComboFinalGetShowsActualModifiersAndDoesNotRetry()
    {
        var mouse = new Mouse();
        using var driver = mouse.Create();
        driver.Pull();
        driver.ReadSynapse();
        int afterSet = 0;
        mouse.ChangeButtonReply = reply =>
        {
            if (mouse.Writes > 0 && ++afterSet == 2) reply[14] = 0x80;
        };
        Assert.Equal(Outcome.ReadbackMismatch, driver.WriteButton(Forward, SaveAs));
        Assert.Equal(SaveAs with { Modifiers = KeyModifiers.RightWin }, driver.LastEdit!.Buttons[Forward]);
        Assert.Equal(Outcome.Locked, driver.WriteButton(Forward, SaveAs));
        Assert.Equal(1, mouse.Writes);
    }

    [Fact]
    public void ComboCannotReplaceLastStandardClickEvenWithHyperShiftClick()
    {
        var mouse = new Mouse();
        using var driver = mouse.Create();
        driver.Pull();
        var shown = driver.ReadSynapse()!;
        Assert.Equal(new ButtonBinding(BindingKind.Mouse, 1), shown.Buttons[new(ViperButton.Left, ButtonLayer.HyperShift)]);
        Assert.Equal(Outcome.Locked, driver.WriteButton(new(ViperButton.Left, ButtonLayer.Standard), SaveAs));
        Assert.Equal(0, mouse.Writes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ComboHyperShiftRejectsStandardLayerReplyAtPullOrPreflight(bool wrongAtPull)
    {
        var mouse = new Mouse();
        using var driver = mouse.Create();
        driver.Pull();
        var slot = Forward with { Layer = ButtonLayer.HyperShift };
        static void WrongLayer(byte[] reply) => reply[11] = 0;
        if (wrongAtPull) mouse.ChangeButtonReply = WrongLayer;
        var shown = driver.ReadSynapse()!;
        Assert.Equal(!wrongAtPull, shown.Buttons.ContainsKey(slot));
        mouse.ChangeButtonReply = WrongLayer;
        Assert.Equal(Outcome.Locked, driver.WriteButton(shown, slot, SaveAs));
        Assert.Equal(0, mouse.Writes);
    }
}
