<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/brand/axis-mark-dark.svg">
  <img src="assets/brand/axis-mark-light.svg" width="64" height="64" alt="Axis">
</picture>

# Axis (执一)

**[Illustrated User Guide](docs/USER_GUIDE.md)** · Start in 3 minutes, then follow the screenshots to adjust your display, switch audio and manage lighting.

**One native Windows 11 control center for the hardware on your desk.** Use Axis to tune your mouse and monitor, route audio or return fan control to the hardware. The desktop app uses WinUI 3 and Win2D, with no WebView2 or WinRing0. Device identification packs are [MIT licensed](protocols/LICENSE).

English · [简体中文](README.zh-CN.md) · [Quick start for contributors](CONTRIBUTING.md) · [Safety](SECURITY.md) · [Changes](CHANGELOG.md) · [Source](https://github.com/xuzhixingstudio-dot/Axis)

**0.1.0 preview · Windows 11 x64 · .NET 10 · WinUI 3 / Win2D**

![Axis desktop in light mode with device status and controls](docs/screenshots/01-desk-light-en.png)

<details>
<summary>View the dark theme and firmware center</summary>

![Axis desktop in dark mode](docs/screenshots/02-desk-dark-en.png)

![Firmware center with official update options](docs/screenshots/04-firmware-lighting-en.png)

</details>

## Try it in 10 seconds

Verify the portable archive (`Axis-<version>-win-x64-portable.zip`) or installer (`Axis-Setup-*.exe`) against `SHA256SUMS.txt`. After extracting or installing the app, open a standard PowerShell window in the application folder and run

```powershell
.\UniHub.Host.exe --mode=mock
```

Select the mouse, change a DPI stage, then inspect the simulated device state. Mock works without drivers, a service or supported hardware. It keeps its own local UI preferences. To build from source, start with [Contributing](CONTRIBUTING.md).

| Start | What it does |
| --- | --- |
| Double-click or `--mode=live-control` | Reads live state and allows supported controls. The first launch can reach real devices. |
| `--mode=live-readonly` | Inspect hardware, reload identification packs and export a local report. Hardware writes are disabled. |
| `--mode=mock` | Exercises the UI against simulated devices. |

## Hardware coverage

Tiers describe the strength of the evidence. Check the specific control and its current readback before relying on it.

| Tier | Examples | What to expect |
| --- | --- | --- |
| 1 · Tested hardware | Sony INZONE M10S, ROG Falchion Ace 75 HE reference keyboard, RTX 5090 D, MSI X870E GODLIKE | Reference-device round trips for selected VCP values, keyboard settings, GPU fans and board cooling. Firmware, transport and driver revisions matter. Some keyboard values round to supported steps. |
| 1 · Partial live coverage | Razer Viper V4 Pro, INZONE H9 II | Receiver, connection and selected state reads. A sleeping device or missing wireless link can leave controls unavailable. Individual writes require their own evidence. |
| 2 · Protocol families | MCCS/DDC, NVML, PawnIO sensors, LampArray, HID++, VIA Raw HID, USB audio | Matching metadata can identify a family. A match alone grants no write capability. |
| 3 · Community | Unknown models, new transports or unverified firmware | Share a minimal fingerprint. New operations require adapter code, review and real-device validation. |

See the [device matrix](docs/SUPPORTED_DEVICES.md) for match rules and capabilities. Logitech HID++ 2.0 mice and QMK/VIA keyboards use read-only HID discovery. The Gigabyte RGB Fusion 2 and ASUS Aura USB motherboard lighting adapter keeps writes locked. Nuvoton NCT679x and supported ITE Super I/O chips provide read-only telemetry via PawnIO. These integrations have passed offline tests and await community hardware confirmation.

Adapters ship as compiled application components. [JSON packs](docs/OPEN_SOURCE_PACK_SPEC.md) describe discovery, appearance and capability hints. They cannot load code, send arbitrary packets or grant privileges. The [architecture RFC](docs/ARCHITECTURE_RFC.md) describes future independent plugin signing. This preview makes no such guarantee.

## Security and coexistence

| Approach | Device access | Anti-cheat and recovery |
| --- | --- | --- |
| Vendor suites | Model-specific services and firmware tools vary by vendor | Check the vendor and game policies. Release the device before switching owners. |
| Legacy WinRing0-based utilities | Kernel access via the legacy driver | Compatibility varies with OS and game policy. Recovery depends on the utility. |
| Axis | Standard desktop app, optional Session 0 service and separately installed PawnIO | No WinRing0, synthetic input or injected game overlay. Device release and automatic-control recovery are explicit controls. |

No anti-cheat approval or zero-risk guarantee is implied. **Never disable security controls to make a driver load.** Start read-only and release devices before using another controller.

For privileged motherboard functions, install the signed driver from [PawnIO](https://pawnio.eu/) separately and verify its publisher in Windows. Choose the service task in Setup, then run Axis as a standard user. Check **Safety** for driver and service status. Unsupported or unavailable channels may remain disabled. The service is unnecessary for Mock.

Setup can upgrade the protected installation in place. It requests a normal service stop and application exit before replacement. Select the service task to restart it, or clear it to unregister it. Uninstall retains `%LocalAppData%\UniHub`, including personal packs and artwork. Other Windows accounts manage their own logon entries.

## Add a device in three steps

1. Launch read-only. In **Safety → Protocol packs**, choose **Export sanitized hardware report**.
2. Inspect `%LocalAppData%\UniHub\reports`. Keep one relevant entry. Remove serial numbers, paths, addresses, raw EDID and personal details.
3. Open a **Device fingerprint** issue with that entry, public model, connection type and desired capability. See the [pack guide](docs/OPEN_SOURCE_PACK_SPEC.md) for local testing.

To preview a read-only adapter and its tests, run the [scaffolding script](scripts/new-adapter.ps1) with `pwsh ./scripts/new-adapter.ps1 -Id SampleVendorHid -Category Pointer -VendorName Acme -WhatIf`. Remove `-WhatIf` to create the files.

## License

Axis is free software under the [GNU GPL v3 or later](LICENSE) (`GPL-3.0-or-later`), without warranty. The device packs (`protocols/packs/*.json`) and firmware catalog (`protocols/firmware/catalog.json`) are offered under the [MIT license](protocols/LICENSE). See [third-party notices](THIRD_PARTY_NOTICES.md) for separate binary terms and corresponding source. Public builds omit vendor product photography.
