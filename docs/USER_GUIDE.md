# Axis Illustrated User Guide

English · [简体中文](USER_GUIDE.zh-CN.md) · [Home](../README.md) · [Supported devices](SUPPORTED_DEVICES.md)

**New to Axis? Try the sandbox first.** Select the mouse, click 800 instead of 1,600 and watch the big number change. Your real mouse stays exactly as it was. To find out what Axis can see on your own PC, open it in read-only mode next.

[Get started](#start) · [Dashboard](#desk) · [Displays](#display) · [Audio](#audio) · [Cooling](#cooling) · [Lighting](#lights) · [Shortcuts and firmware](#firmware) · [Add a driver](#drivers) · [FAQ](#faq)

<a id="start"></a>
## Get started in 3 minutes

### 1. Pick a download and get the checksum file

Follow **Source** on the [project home page](../README.md), then open **Releases → 0.1.0 preview → Assets**. These files are for Windows 11 x64. If the files below aren't listed yet, wait for the release. Avoid copies from third-party download sites.

| What you want | File to download | After verification |
| --- | --- | --- |
| A Start menu shortcut for everyday use (recommended) | `Axis-Setup-0.1.0.exe` | Follow the installer, then search for **Axis** in Start. |
| A quick try without installing | `Axis-0.1.0-win-x64-portable.zip` | Right-click the ZIP, choose **Extract All** and open the extracted folder. |

Download `SHA256SUMS.txt` from **the same release** into the same folder. Verify the file before running the installer or extracting the ZIP.

### 2. Check the file before opening it

1. Click the address bar in the folder where you saved the download, type `powershell` and press Enter. Paste this line and press Enter. For the ZIP, replace the filename inside the quotes with the ZIP filename above.

   ```powershell
   (Get-FileHash -Algorithm SHA256 -LiteralPath '.\Axis-Setup-0.1.0.exe').Hash
   ```

2. Open `SHA256SUMS.txt` in Notepad. Find the line with **your exact filename**. All 64 characters of the result must match the value on that line. Uppercase and lowercase letters are equivalent. Stop if the line is missing, the values differ or you're unsure where the file came from. [Microsoft’s file verification guide](https://learn.microsoft.com/en-us/powershell/module/microsoft.powershell.utility/get-filehash)
3. This preview lacks a commercial code signature. You may see a blue [Windows SmartScreen warning](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/publish-first-app). A matching checksum only tells you the file matches the list. **Only if you trust the source, the checksum matches and the warning is solely about an unrecognized app**, select **More info → Run anyway**. If Windows detects a threat or blocks the option, stop. Leave protection on.

### 3. Choose how to open Axis

The installed app lives in `%ProgramFiles%\UniHub`. For the portable version, open the extracted folder containing `UniHub.Host.exe`. To use either command below, type `powershell` in that folder's address bar and press Enter. Paste the command and press Enter again. Use a normal, non-administrator window.

| Goal | How to start | What happens |
| --- | --- | --- |
| Control real devices | Double-click the **Axis** shortcut or `UniHub.Host.exe` | Axis reads your hardware and lets you change supported settings. |
| Run a read-only checkup | `.\UniHub.Host.exe --mode=live-readonly` | Inspect real devices and export a report without writing to hardware. |
| Try the sandbox in 10 seconds | `.\UniHub.Host.exe --mode=mock` | Explore simulated devices. No matching hardware, driver or service required. |

To switch modes, right-click the Axis icon in the taskbar notification area, exit the app and reopen it using the table above.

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

**Do I need PawnIO?** Skip it for a mouse, headset, monitor or the sandbox. For supported motherboard sensors, board fan and pump control, or DDR5 lighting that requires it, download the Microsoft-signed driver separately from the [PawnIO website](https://pawnio.eu/). Choose the **Official** edition. Avoid the unsigned **Unrestricted** edition. Check the publisher. In Axis setup, select **Install or restart the Axis service**, then check the driver and service under **Tools → Safety & diagnostics**. Keep Windows security protections on.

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

1. **Find the device identifiers.** Start in read-only mode. Go to **Tools → Safety & diagnostics → Protocol packs & detection** and select **Export redacted report**. Open the report in `%LocalAppData%\UniHub\reports\`. Find `vid`, `pid`, `usagePage` and `reportLength` in the same entry for your mouse.
2. **Create a file in Notepad.** Copy the example and follow the [pack specification](OPEN_SOURCE_PACK_SPEC.md) to replace the model and matching fields with your own values. The product ID `BEEF` is fictional. Use this example only for a mouse confirmed to support HID++ 2.0 long reports and battery readings. Save as `%LocalAppData%\UniHub\packs\example-pointer.json`. Choose **All files** and UTF-8 to avoid an extra `.txt` extension.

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

3. **Return to the same page and select Reload packs.** Check the match immediately, without restarting. If nothing matches, check the diagnostics and compare all four fields. This pack only identifies the model and maps a read-only capability. It cannot run arbitrary code, add a read command or grant write access.

For a custom image, follow the [naming guide](../assets/devices/README.md) and put a transparent PNG in `%LocalAppData%\UniHub\assets\devices\`. To share your pack, add the tested JSON to `protocols/packs/` in the repository and follow the [contribution guide](../CONTRIBUTING.md) to open a PR with redacted evidence and test coverage.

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

1. Paste `%LocalAppData%\UniHub\assets\devices\` into File Explorer's address bar. Create any missing folders.
2. Use your own or a licensed transparent PNG (RGBA), up to 4096 pixels on each side and 8 MiB per file. For example, a Studio Mouse 2 with the finish black would use `studio-mouse-2-black.png`.
3. Return to the dashboard and wait for the next refresh. If Axis has no recognized finish for the device, it keeps the vector illustration. See the [image naming guide](../assets/devices/README.md) for details. Keep the photo local and hide serial numbers, names and private background details before sharing screenshots.

### Why does it say the mouse is asleep or the headset needs power?

Windows can see the receiver before the wireless device connects. Move the mouse or turn on the headset and wait a few seconds. If readings are still missing, check the battery and connection, then try **Sync again** where available.

### Will upgrading or uninstalling erase my settings and pictures?

The installer keeps your settings, custom device packs and pictures in `%LocalAppData%\UniHub`. Upgrade in the original installation folder. Keep the service option checked if you still need cooling control. Unchecking it removes the service.

### Axis recognizes my model but a feature is missing. How can I request support?

1. Start in read-only mode using the command above. Go to **Tools → Safety & diagnostics → Protocol packs & detection** and click **Export redacted report**.
2. Open the report in `%LocalAppData%\UniHub\reports` and copy only the entry for the device in question. **Review it yourself before posting.** Remove personal paths, serial numbers, account names, IP or MAC addresses, raw display identification data (EDID) and other private details.
3. Follow **Source** on the [home page](../README.md), then **Issues → New issue → Device fingerprint**. Paste the single reviewed entry, public model name, connection type, what happened and what you'd like to do. Leave out the full report and photos.
