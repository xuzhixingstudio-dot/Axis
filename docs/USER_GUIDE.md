# Axis Illustrated User Guide

English · [简体中文](USER_GUIDE.zh-CN.md) · [Home](../README.md) · [Supported devices](SUPPORTED_DEVICES.md)

<a id="start"></a>
## Get started in 60 seconds

1. **Download.** On Windows 11 x64, open **Assets** on the [official releases page](https://github.com/xuzhixingstudio-dot/Axis/releases) and choose `Axis-Setup-*.exe`. If the files are missing, wait for the release. To verify your download first, see [file checks](#verify).
2. **Install.** Check the source, double-click the installer and approve the Windows permission prompt. Leave the defaults in place. Brightness, volume and the demo work without the optional service. [Check which Windows warning you see](#windows) before proceeding.
3. **Try a control.** Select **Open Axis to control my PC** on the last setup screen, or open **Axis** from Start. Move a brightness or volume slider a little on the dashboard. This reads real devices and changes supported settings. If a slider is grey, see [Displays](#display) or [Audio](#audio).

### Try a 10-second demo without accessing your devices

Leave the launch box clear on the last setup screen. Choose **Axis (Demo Mode)** in Start, or **执一（体验模式）** if you installed in Chinese. Open **Tools** and check that **Mock Desk** has a check mark. Select the mouse and pick another DPI stage. Watch the number change. Mock Desk uses simulated devices and saves its own local UI preferences.

### Switch modes while Axis is open

Open **Tools** at the top right. The check mark shows the current mode. Clicking another shortcut while Axis is running may just bring the existing window forward. Use the menu to switch.

| Choose | What happens |
| --- | --- |
| **This PC** | Read real devices and change supported settings. This is the default for the regular shortcut. |
| **Read-Only** | Read real devices, reload identification packs and export reports without writing to hardware. |
| **Mock Desk** | Practice with simulated devices. No matching hardware, driver or service is required. |

When leaving a live mode, wait for Axis to return control. If a safety check fails, follow the prompt and retry. To avoid reading your hardware from the very start, launch the demo shortcut first.

**Using high scaling at 1080p?** The window adapts to the available desktop space. When space is tight, panels stack vertically. Scroll down to find quick controls. The screenshots show a wide window.

**Portable version.** Download `Axis-*-win-x64-portable.zip`, right-click it, choose **Extract All** and double-click `UniHub.Host.exe` in the extracted folder. This opens live control. The ZIP creates no Start shortcuts. To start directly in Mock Desk, see [launch commands](#verify).

<a id="windows"></a>
### Which Windows prompt do you see?

- **Permission to install.** Windows asks for installation privileges when you double-click Setup. The finish screen tries to launch Axis with your original user privileges. If you chose **Run as administrator** or launched Setup from an elevated terminal, it may be unable to return to standard privileges. If Axis reports elevated or unknown privileges, reopen it from Start as a standard user.
- **[Microsoft Defender SmartScreen](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)** may say “Windows protected your PC.” This preview is unsigned. Consider **More info → Run anyway** only if the warning is solely about an unrecognized app, you trust the source, [the checksum matches](#verify) and Windows offers that option. Stop if a threat is detected, the option is missing or the source is uncertain.
- **[Smart App Control](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)** can block the app outright. There is no individual app exception. Keep protection on and wait for a trusted signed build. A matching checksum cannot lift the block.

<a id="verify"></a>
<details>
<summary>Advanced file checks and launch commands (optional)</summary>

**Check the download.** Save `SHA256SUMS.txt` from the same release beside your installer or ZIP. Type `powershell` in the download folder’s address bar and press Enter. Pick the matching line below and use the exact name of your file.

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath '.\Axis-Setup-0.1.0.exe').Hash
(Get-FileHash -Algorithm SHA256 -LiteralPath '.\Axis-0.1.0-win-x64-portable.zip').Hash
```

Open the list in Notepad. Find the same filename and compare **all 64 hexadecimal characters**, ignoring letter case. Stop if the entry is missing or the values differ. A match confirms the file agrees with the list. It cannot prove the file is safe. [Microsoft’s file verification guide](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.utility/get-filehash)

**Choose a startup mode.** Exit any running copy of Axis first. Open a standard PowerShell window in `%ProgramFiles%\UniHub` or the extracted portable folder and run one command.

| Mode | Command |
| --- | --- |
| This PC | `.\UniHub.Host.exe --mode=live-control` |
| Read-Only | `.\UniHub.Host.exe --mode=live-readonly` |
| Mock Desk | `.\UniHub.Host.exe --mode=mock` |

</details>

[Get started](#start) · [Dashboard](#desk) · [Displays](#display) · [Audio](#audio) · [Cooling](#cooling) · [Lighting](#lights) · [Shortcuts and firmware](#firmware) · [Add a driver](#drivers) · [FAQ](#faq)

<a id="desk"></a>
## Find your way around the dashboard

![Light dashboard with device tabs at the top, mouse controls on the left, sound and brightness on the right, and lighting and temperatures below](screenshots/01-desk-light-en.png)

**Check the top left first.** “Sandbox” means you're using simulated devices. All four screenshots show the native app in this mode with vector illustrations. On your PC, the controls available depend on the model, connection and readings Axis can get.

| Top tab | What to do here |
| --- | --- |
| **Dashboard** | Pick a device in the second row or open **All**. Click **Fine-tune** on the left for more settings. Quick controls on the right include volume and brightness. |
| **Audio & video** | Switch headphones, adjust volume, pick a primary screen or toggle HDR. |
| **Lighting** | Change one lighting zone, a single memory stick or the whole desk. |
| **Scenes** | Check which settings a preset will change before you apply it. |

**Switch languages** by opening **Tools** (工具) at the top right and choosing **简体中文** or **English** in the first row. The change takes effect immediately, and Axis remembers your choice the next time you open it. The separate language button in the screenshots has moved into **Tools**.

**Tools** also opens diagnostics, firmware maintenance and the floating battery window. Click the sun or moon at the top right to switch instantly between bright white and dark OLED themes. **Competitive** reduces how often Axis refreshes readings and turns off transitions while keeping cooling policies active.

![Dark dashboard with Tools and the moon icon at the top right](screenshots/02-desk-dark-en.png)

<details>
<summary>Compare the light dashboard in Chinese. To switch back, choose 工具 → English at the top right.</summary>

![Chinese dashboard with 深度调节 for Fine-tune and 快捷操控 for Quick controls](screenshots/03-desk-light-zh.png)

</details>

**Read the text next to each device dot.** Green usually means online with data available. Gray can mean offline, asleep or awaiting a reading. Amber can mean Axis is reading, has released the device or is in maintenance. Red means a reading needs checking. Pause before applying the same change again.

- **Read only** means you can look but can't change that setting. Some controls can be locked even with a green dot.
- **Vendor software may be using this device** means another app could be controlling it. Check the app name in **Tools → Safety & diagnostics**, then follow the [conflict tips](#lights).

<a id="display"></a>
## 1. Adjust brightness, use a second screen or switch HDR

- **Picture settings.** Open **Dashboard → Monitor → Fine-tune → Picture**. Drag **Brightness** or **Contrast**. If a slider is gray, make sure the screen is active and check the message beside it.
- **Screen layout.** Open **Audio & video**. On the right, pick a screen in the single-display presets to use it alone. To extend the desktop again, click **More** beside the inactive secondary screen. That's the label for extending to that screen in this preview. Click **HDR on** or **HDR off** on a supported active screen to toggle HDR.

**If the screen goes black, wait 15 seconds. Avoid pressing Enter blindly.** A layout or HDR change can leave the window out of sight. Select **Keep changes** only if the picture looks right. Otherwise choose **Revert now**. When the countdown ends without confirmation, Axis automatically tries to restore the previous settings. If it reports a failure, choose **Retry rollback**.

> **Switching HDMI or DisplayPort inputs has no automatic rollback.** Use the monitor's physical controls to switch back. Avoid changing screens during a remote session.

<a id="audio"></a>
## 2. Move sound from speakers to headphones

In **Audio & video**, find the headphones on the left and choose **Set default**. Look for **Default playback**, then raise the volume gradually. Click the speaker icon to mute. **Use for calls** controls the separate communications default. For a quick switch, use **Default audio** on the dashboard.

**Why do studio monitors get an extra step?** Speakers and audio interfaces may have physical gain knobs. Switching to them unexpectedly can be loud. Turn the knob down first. For a protected output, click **Sound settings** and choose the output in Windows. You can also use Windows when default switching is unavailable in Axis.

When you raise a protected monitor output **above 80%**, Axis asks for confirmation. This warning does not cap the volume or guarantee a safe listening level.

<a id="cooling"></a>
## 3. Check GPU fans, motherboard fans and the pump

From the dashboard choose **GPU → Fine-tune → Cooling & power** or **Board → Fine-tune → Cooling**. Leave **Auto control** in place if you only want to watch temperatures and speeds.

- **0 RPM** means zero revolutions per minute. Some graphics cards stop their fans when cool and in automatic mode. If temperatures keep climbing with the fans stopped, or the pump reads zero, stop heavy workloads and check the cooling system.
- **A fan curve** tells the fan how fast to spin at each temperature. Pick a fan, drag the points and select **Apply curve** after checking them. On a motherboard, **hysteresis** sets how far the temperature must change before the fan responds. A **delay** makes it wait for the change to last. Both help prevent constant speeding up and slowing down.
- **Hand control back in one click.** Select **Auto for all** on the current device. Check that the fans show automatic control again. If you adjusted both the GPU and the board, do this on each.
- **The pump has a minimum speed setting.** Taking control needs separate confirmation. The minimum is 40%, and zero is blocked. If sensor updates stop for 3 seconds, or on normal exit or sleep, Axis tries to return control to the hardware. Don't rely on force-quitting or pulling power to restore it.

**Do I need PawnIO?** Skip it for a mouse, headset, monitor or Mock Desk. For extra readings, open **Tools → Board and CPU sensors** in an installed copy and check which readings you might gain. If prompted, download and verify the [PawnIO](https://pawnio.eu/) installer. Open the wizard, check the publisher and choose **Official**. Avoid **Unrestricted**. Once the driver is ready, select **Enable service** and refresh to check actual readings. Portable copies cannot elevate to install components. Keep Windows security protections on.

<a id="lights"></a>
## 4. Turn off one light or darken the whole desk

| Goal in **Lighting** | What to click |
| --- | --- |
| Turn off one motherboard zone | In **Board lighting zones**, pick a specific zone in the dropdown, then **Turn off this zone**. Check the selection before clicking a color. Colors apply immediately, including when **All zones** is selected. |
| Change one DDR5 stick | Under **RAM lighting**, select a stick such as **DIMM 1**, then choose an available effect like static or breathing, or **Turn selection off**. Numbers may differ from the slot labels printed on the board. |
| Darken the desk for the night | Choose **Desk lights off**. Check the result to see what changed and what was skipped. Receiver LEDs have separate controls. |

**Wrong color?** Click **Undo** in the notification at the bottom while it's visible. Some actions can't be undone. **Restore lighting** returns supported items to a previously recorded state and can affect more than the last change.

**Device busy?** MSI Center, GCC, Armoury Crate, Synapse, G HUB and iCUE may compete for control. Check **Tools → Safety & diagnostics**, exit the relevant app normally and read the device again. To keep using the vendor app, select the device on the dashboard and click **Release**.

<a id="firmware"></a>
## 5. Onboard shortcuts, macros and official updates

**Make a mouse side button copy text.** On a supported mouse, go to **Fine-tune → Buttons**, pick the side button and choose **Keyboard key**. Set C as the main key, select Ctrl, check the preview and click **Apply mapping**. Keep one working left-click button.

**Need a sequence of keys?** On a device with a **Macros** tab, pick a slot, add a shortcut or click **Start recording**. Review the steps, click **Write to device & verify** and confirm. **Writing replaces the selected slot. Writing an empty draft clears it.** If you see only **Shortcut**, stick to a single key combination. If the write is unconfirmed, read the device again and check what actually changed.

“Onboard” means the device stores and plays the action itself. Axis does not simulate keyboard or mouse input through `SendInput`. Check the rules of your game or tournament before using macros.

![Firmware update center with device models and versions on the left and official tools or support options on the right](screenshots/04-firmware-lighting-en.png)

The yellow notice means this is a rehearsal. Both the download and the signature check are simulated. For real devices, open **Tools → Firmware updates / maintenance**.

1. **Match the model.** Check the device label and current version. Click **Release & Download Official Tool** or **Release and open official site**. Axis lets go of the selected device so the vendor can take over. Stop if release is unconfirmed.
2. **Start the vendor tool yourself.** For a directly downloaded executable, check the publisher beside **Verified** before clicking **Launch Official Tool**. If you use **Official Page**, follow the vendor's instructions. Check any archive marked unsigned separately. Axis never runs downloads automatically or flashes firmware for you.
3. **Come back after the update.** Close the vendor tool and choose **Re-check Version** or **Update finished · Read again and resume**. Compare the versions. If a reading is missing, check on the device or in the official tool.

<a id="drivers"></a>

## How to Add Your Own Peripheral Driver

Check the [supported devices](SUPPORTED_DEVICES.md) first. If a similar mouse works and Axis just needs to recognize your model, try option 1. If reading the battery requires a new command, use option 2.

### Option 1: Add model recognition in five minutes with a JSON pack (no coding)

This works with existing families such as Logitech HID++ 2.0, QMK/VIA, DDC/CI, LampArray, NVML and some Nuvoton/ITE sensors. For OpenRGB lighting, check the existing adapter first. The pack format does not accept `OpenRGB` as a `protocolFamily` value.

1. **Find the device identifiers.** On the live dashboard, choose **Request device support** and select the unrecognized mouse. Find `vid`, `pid`, `usagePage` and `reportLength` in the same preview entry. You can do this without submitting the report.
2. **Create a file in Notepad.** Copy the example and follow the [pack specification](OPEN_SOURCE_PACK_SPEC.md) to replace the model and matching fields with your own values. The product ID `BEEF` is fictional. Use this example only for a mouse confirmed to support HID++ 2.0 long reports and battery readings. Save as `example-pointer.json`. Choose **All files** and UTF-8. Keep the file within 128 KB.

```json
{
  "version": 1,
  "id": "example-pointer",
  "license": "MIT",
  "verifiedOnHardware": false,
  "forbiddenOpcodes": ["firmware", "bootloader", "flash", "ota", "bios", "vbios"],
  "rules": [
    {
      "model": "Example Pointer",
      "protocolFamily": "hidpp2",
      "vid": "046D",
      "pid": "BEEF",
      "usagePage": "FF00",
      "reportLength": 20,
      "permission": "read",
      "capabilities": ["battery"]
    }
  ]
}
```

3. **Choose Tools → Safety & diagnostics → Import recognition pack…** Select the file, review the model and match conditions, then select **Import**. Axis reloads the packs. If nothing matches, check all four fields. Imported packs grant no write or control permissions.

Use **Choose image…** on the dashboard to change a device photo. To share your pack, add the tested JSON to `protocols/packs/` in the repository and follow the [contribution guide](../CONTRIBUTING.md) to open a PR with redacted evidence and test coverage.

### Option 2: Build a C# driver for a new brand or protocol with read and write support

The current release compiles drivers into the app. Read the [safety rules](../SECURITY.md) and start in the repository root.

**1. Generate a read-only starting point.** Run the [scaffolding script](../scripts/new-adapter.ps1) in PowerShell 7.4 or later. Append `-WhatIf` to preview the files first.

```powershell
pwsh ./scripts/new-adapter.ps1 -Id AcmeMouse -Category Pointer -VendorName Acme
```

The driver goes in `src/adapters/UniHub.Adapter.AcmeMouse/` and its independent test project in `tests/UniHub.Adapter.AcmeMouse.Tests/`.

**2. Replace the sample protocol.** Declare capabilities in `manifest.json`, then work through these four parts.

- `Probe.cs` identifies the device without writing. Distinguish an online receiver from an awake mouse.
- `Codec.cs` encodes and decodes bytes without file or device I/O. Never include firmware, bootloader or flash commands.
- `Driver.cs` reads the current state on connection and reconnection (Pull-First). After a write, issue a separate read. On mismatch, stop writing and show the target and actual values. Provide one-click release of device handles.
- `fixtures/` holds samples stripped of serial numbers and real capture times. Use them in `tests/` to cover normal responses, sleeping devices and readback mismatches.

**3. Connect the driver to the existing interface.** Add both projects to `UniHub.sln` and `UniHub.CrossPlatform.slnf`. Under the five-layer rules, adapters depend only on shared contracts and transport. Bind the adapter only in `src/UniHub.Host/` or `src/UniHub.Daemon/` and map its features to standard `UniHub.Shared` capabilities. **Do not add a brand-specific page to `UniHub.UI`.** Keep references optional so the entire solution builds without errors when the adapter directory is removed.

**4. Verify locally on Windows.** Check the protocols, regenerate the device list, build and run the tests in order.

```powershell
pwsh ./scripts/validate-protocols.ps1
pwsh ./scripts/generate-supported-devices.ps1
dotnet build UniHub.sln -c Release
dotnet test UniHub.sln -c Release --no-build -m:1
```

After offline tests pass, follow the [contribution guide](../CONTRIBUTING.md) to report hardware reads, write readbacks and restoration separately. Mark anything you did not test as unverified.

<a id="faq"></a>
## Tips and frequently asked questions

### How do I use my own mouse or keyboard photo?

1. Select the device on the live dashboard and click **Choose image…**.
2. Pick your own or a licensed PNG or JPG up to 24 MiB and 32 megapixels. The image stays on this PC. Hide serial numbers, names and private background details before sharing screenshots.
3. **Restore default** moves your custom image to the Recycle Bin. **Undo** is available during this session. For manual setup see the [image naming guide](../assets/devices/README.md).

### Why does it say the mouse is asleep or the headset needs power?

Windows can see the receiver before the wireless device connects. Move the mouse or turn on the headset and wait a few seconds. If readings are still missing, check the battery and connection, then try **Sync again** where available.

### Will upgrading or uninstalling erase my settings and pictures?

The installer keeps your settings, custom device packs and pictures in `%LocalAppData%\UniHub`. Setup stops the service and closes Axis before replacing files. A fresh install leaves the service off by default. An upgrade keeps it, restarting it only if it was running. Only selecting **Remove the existing Axis service** or uninstalling Axis removes it.

### How do I request support for an unrecognized device or a missing feature?

1. On the live dashboard, choose **Request device support** and select only the unrecognized devices you want to report. You can also open it from **Tools → Safety & diagnostics → Protocol packs & detection**.
2. Check **Report preview** for serial numbers, paths, addresses and personal details. Choose **Copy text** or **Save to file…**. Axis builds the report locally.
3. Select **Open GitHub form**, paste the reviewed text into the blank form, add the public model, connection type and desired feature, then submit it yourself. Axis never uploads the report. For an already recognized device, follow **Source** on the [home page](../README.md) and describe the missing feature in Issues.
