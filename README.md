<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/brand/axis-mark-dark.svg">
  <img src="assets/brand/axis-mark-light.svg" width="64" height="64" alt="Axis">
</picture>

# Axis (执一)

**Adjust brightness, change the volume and manage your peripherals in one window.** Windows 11 x64 · 0.1.0 preview

[简体中文](README.zh-CN.md) · **[Illustrated user guide](docs/USER_GUIDE.md)** · [Supported devices](docs/SUPPORTED_DEVICES.md) · [Contributing](CONTRIBUTING.md) · [Safety](SECURITY.md) · [Changes](CHANGELOG.md) · [Source](https://github.com/xuzhixingstudio-dot/Axis)

## Get started in 60 seconds

1. **Download** `Axis-Setup-*.exe` from **Assets** on the [official releases page](https://github.com/xuzhixingstudio-dot/Axis/releases). If the files are missing, wait for the release.
2. **Double-click the installer** after checking the source. Approve the Windows prompt. Keep the default options for everyday brightness and volume controls. The background service is optional.
3. **Open Axis** from Start. Move the volume or brightness slider a little on the dashboard. Axis reads your hardware and applies changes to real devices. Available controls depend on your hardware.

**Want a 10-second demo first?** Leave the launch box clear on the last setup screen. Choose **Axis (Demo Mode)** in Start (**执一（体验模式）** for Chinese setup). Already running Axis? Choose **Tools → Mock Desk**. Check that Mock Desk is active, select the mouse and pick another DPI stage. The number changes without changing your real mouse. No driver or service is required.

**Tools** also lets you choose **This PC** or **Read-Only**. On a 1080p screen at high scaling, the layout adjusts to the available space. [See modes and portable setup](docs/USER_GUIDE.md#start)

> This preview is unsigned. [SmartScreen can warn about an unrecognized app. Smart App Control can block it outright.](docs/USER_GUIDE.md#windows) Stop if blocked and keep protection on. If you chose **Run as administrator** for Setup, the finish screen may still launch with elevated privileges. Open Axis from Start instead.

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

![Axis desktop in light mode with device status and controls](docs/screenshots/01-desk-light-en.png)

<details>
<summary>View the dark theme and firmware center</summary>

![Axis desktop in dark mode](docs/screenshots/02-desk-dark-en.png)

![Firmware center with official update options](docs/screenshots/04-firmware-lighting-en.png)

</details>

Axis uses .NET 10, WinUI 3 and Win2D, with no WebView2 or WinRing0. Device identification packs are [MIT licensed](protocols/LICENSE).

## Hardware coverage

Tiers describe the strength of the evidence. Check the specific control and its current readback before relying on it.

| Tier | Examples | What to expect |
| --- | --- | --- |
| 1 · Tested hardware | Sony INZONE M10S, ROG Falchion Ace 75 HE reference keyboard, RTX 5090 D, MSI X870E GODLIKE | Reference-device round trips for selected VCP values, keyboard settings, GPU fans and board cooling. Firmware, transport and driver revisions matter. Some keyboard values round to supported steps. |
| 1 · Partial live coverage | Razer Viper V4 Pro, INZONE H9 II | Receiver, connection and selected state reads. A sleeping device or missing wireless link can leave controls unavailable. Individual writes require their own evidence. |
| 2 · Protocol families | MCCS/DDC, NVML, PawnIO sensors, LampArray, HID++, VIA Raw HID, USB audio | Matching metadata can identify a family. A match alone grants no write capability. |
| 3 · Community | Unknown models, new transports or unverified firmware | Share a minimal fingerprint. New operations require adapter code, review and real-device validation. |

See the [device matrix](docs/SUPPORTED_DEVICES.md) for match rules and capabilities. Supported Logitech HID++ 2.0 mice and QMK/VIA keyboards can report read-only status. D3DKMT supplies additional read-only metrics for AMD and Intel GPUs. The Gigabyte RGB Fusion 2 and ASUS Aura USB motherboard lighting adapter keeps writes locked. Nuvoton NCT679x and supported ITE Super I/O chips provide read-only telemetry via PawnIO. These integrations have passed offline tests and await community hardware confirmation.

Adapters ship as compiled application components. [JSON packs](docs/OPEN_SOURCE_PACK_SPEC.md) describe discovery, appearance and capability hints. They cannot load code, send arbitrary packets or grant privileges. The [architecture RFC](docs/ARCHITECTURE_RFC.md) describes future independent plugin signing. This preview makes no such guarantee.

## Security and coexistence

| Approach | Device access | Anti-cheat and recovery |
| --- | --- | --- |
| Vendor suites | Model-specific services and firmware tools vary by vendor | Check the vendor and game policies. Release the device before switching owners. |
| Legacy WinRing0-based utilities | Kernel access via the legacy driver | Compatibility varies with OS and game policy. Recovery depends on the utility. |
| Axis | Standard desktop app, optional Session 0 service and separately installed PawnIO | No WinRing0, synthetic input or injected game overlay. Device release and automatic-control recovery are explicit controls. |

No anti-cheat approval or zero-risk guarantee is implied. **Never disable security controls to make a driver load.** Start read-only and release devices before using another controller.

In an installed copy, open **Tools → Board and CPU sensors** to see which readings you might gain. If prompted, verify and open the [PawnIO](https://pawnio.eu/) wizard, choose **Official**, then enable the service separately. Check **Safety & diagnostics** for status. Portable copies cannot elevate to install components. Mock needs no service.

Setup can upgrade the protected installation in place. It requests a normal service stop and application exit before replacement. Setup keeps the existing service by default. A running service restarts and a stopped service stays stopped. Only selecting **Remove the existing Axis service** or uninstalling Axis removes it. Uninstall retains `%LocalAppData%\UniHub`, including personal packs and artwork. Other Windows accounts manage their own logon entries.

## Add a device in three steps

1. On the live dashboard, choose **Request device support** and select only the unrecognized devices you want to report. You can also open it from **Tools → Safety & diagnostics → Protocol packs & detection**.
2. Check **Report preview** for serial numbers, paths, addresses and personal details. Choose **Copy text** or **Save to file…**. Axis builds the report locally.
3. Select **Open GitHub form**, paste the reviewed text into the blank form, add the public model, connection type and desired feature, then submit it yourself. Axis never uploads the report. See the [pack guide](docs/OPEN_SOURCE_PACK_SPEC.md) for local testing.

To preview a read-only adapter and its tests, run the [scaffolding script](scripts/new-adapter.ps1) with `pwsh ./scripts/new-adapter.ps1 -Id SampleVendorHid -Category Pointer -VendorName Acme -WhatIf`. Remove `-WhatIf` to create the files.

## License

Axis is free software under the [GNU GPL v3 or later](LICENSE) (`GPL-3.0-or-later`), without warranty. The device packs (`protocols/packs/*.json`) and firmware catalog (`protocols/firmware/catalog.json`) are offered under the [MIT license](protocols/LICENSE). See [third-party notices](THIRD_PARTY_NOTICES.md) for separate binary terms and corresponding source. Public builds omit vendor product photography.
