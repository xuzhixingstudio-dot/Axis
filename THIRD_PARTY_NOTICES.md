# Axis (执一) third-party notices

Axis code is GPL-3.0-or-later. The repository's [MIT grant](protocols/LICENSE) covers the JSON device packs and the firmware catalog (`protocols/firmware/catalog.json`). Upstream components retain their own copyright and license. Product names belong to their owners. No vendor photographs are licensed by this project.

## Hardware components

| Component | Distribution and corresponding source |
| --- | --- |
| LibreHardwareMonitorLib 0.9.6 © LibreHardwareMonitor contributors | [MPL-2.0](https://www.mozilla.org/MPL/2.0/). Unmodified win-x64 net10.0 DLL from [NuGet](https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.6). [Complete source at 3d331e3370efb858411f19511373eff65a218701](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/archive/3d331e3370efb858411f19511373eff65a218701.zip). SHA-256 `984b539048880d37257a5edeab36378152c54943069f400d68a34565292d35da`. Preserve the file-level notices and provide source for any covered changes. Only this assembly is selected from the package. Its embedded modules differ from the separate file below. |
| PawnIO.Modules 0.2.12, SmbusPIIX4.bin © 2025 Steve-Tech | [LGPL-2.1-or-later](https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html). [Signed release](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12) and [complete source ZIP](https://github.com/namazso/PawnIO.Modules/archive/refs/tags/0.2.12.zip). The exact upstream tag is `0.2.12` (no v prefix). SHA-256 `91f9b4b1c39e3d399ce48477a89d8f6bd3e58a2241064a4daec3a1513dff56e5`. The license is in `protocols/pawnio/PawnIO.Modules.LICENSE` in source and `PawnIO.Modules.LICENSE` in packages. |
| PawnIO driver and hardware vendor runtimes | External prerequisites. Obtain [PawnIO](https://pawnio.eu/), [NVIDIA NVML](https://developer.nvidia.com/management-library-nvml) and other drivers directly from their publishers under their terms. No driver installer is included. |

### Rebuilding the separate module

Extract the source ZIP. Follow the [tagged build workflow](https://github.com/namazso/PawnIO.Modules/blob/0.2.12/.github/workflows/ci.yml) in an isolated Oracle Linux 9 x86-64 build environment. The archive includes the Pawn compiler RPM, its source RPM, the headers and module sources. From the extracted root run

```sh
dnf install -yq _pawn/pawn-*.x86_64.rpm
pawncc ./SmbusPIIX4.p '-iinclude' '-C64' '-;+' '-(+' '-p'
```

This produces unsigned AMX bytecode. Upstream signing is separate. Production checks the signed file hash in the publish, installation and hardware paths. To integrate a modified version, rebuild Axis from corresponding source with the approved replacement module and matching checks. Respect driver signing requirements. Users retain the LGPL rights to modify the library and debug those modifications.

## Windows application and toolchain

| Component | Terms and source or distribution |
| --- | --- |
| Microsoft.WindowsAppSDK.WinUI, Base, Foundation and InteractiveExperiences 2.7.2 | © Microsoft. Each [NuGet component](https://www.nuget.org/packages/Microsoft.WindowsAppSDK.WinUI/2.7.2) has Microsoft's Windows App SDK binary EULA in `license.txt`. See also package notices. [Windows App SDK source](https://github.com/microsoft/WindowsAppSDK) and [WinUI source](https://github.com/microsoft/microsoft-ui-xaml) have separate terms. |
| Microsoft.Graphics.Win2D 1.4.0 | © Microsoft Corporation. The [Win2D source license](https://github.com/microsoft/Win2D/blob/winappsdk/main/LICENSE.txt) is MIT. The [official NuGet package](https://www.nuget.org/packages/Microsoft.Graphics.Win2D/1.4.0) supplies `Microsoft.Graphics.Canvas.dll` and `Microsoft.Graphics.Canvas.Interop.dll`. Its `Win2d.githash.txt` records `57e06e2c24703526f500035129251d063881a44d`. See the binary redistribution status below. |
| System.ServiceProcess.ServiceController 10.0.0 | [MIT, .NET runtime source](https://github.com/dotnet/runtime/tree/v10.0.0/src/libraries/System.ServiceProcess.ServiceController). |
| .NET 10 and Windows Desktop runtime | Self-contained win-x64. The servicing patch follows the installed SDK. Check the packaged `*.deps.json` for exact runtime versions. [Runtime](https://github.com/dotnet/runtime), [WinForms](https://github.com/dotnet/winforms) and [WPF](https://github.com/dotnet/wpf) source is MIT with additional upstream notices. [Microsoft distributions](https://dotnet.microsoft.com/en-us/dotnet/microsoft-software-license-terms) carry Microsoft terms. |
| Windows SDK BuildTools 10.0.26100.4654 and BuildTools.MSIX 1.7.251221100 | Build-only. [Windows SDK license](https://aka.ms/WinSDKLicenseURL) and [MSIX package](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools.MSIX/1.7.251221100) sdk_license.txt. |
| Microsoft.Web.WebView2 1.0.3719.77 | [Microsoft package terms](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3719.77). Metadata dependency with assets excluded. Release validation rejects WebView2 files. |
| Inno Setup 6.3 or newer 6.x | Optional setup compiler and installer engine. [License](https://jrsoftware.org/files/is/license.txt) and [source](https://github.com/jrsoftware/issrc). Record the installed compiler version per build. |

### Win2D binary redistribution status

The 1.4.0 NuGet manifest sets `requireLicenseAcceptance` to `true` and lists `http://www.microsoft.com/web/webpi/eula/eula_win2d_10012014.htm` as its `licenseUrl`. That address redirected to [Web development on Windows](https://learn.microsoft.com/en-us/windows/web/) when checked. The package contains neither a license expression nor a bundled license text.

Redistribution terms for these Microsoft-built DLLs remain unverified. The repository's MIT license alone does not establish the terms of the NuGet binaries. Obtain and retain the applicable terms from Microsoft before redistributing these binaries.

## Tests and Web reference

These development dependencies are outside the native payload. Versions below match the direct references and lockfile.

| Components | License and source |
| --- | --- |
| Microsoft.NET.Test.Sdk 17.14.1, Microsoft.Extensions.TimeProvider.Testing 10.0.0 | MIT · [VSTest](https://github.com/microsoft/vstest/tree/490850ae3fdc1b470e3804ceab4f6a41cf89ae51), [Extensions](https://github.com/dotnet/extensions/tree/fbd393616ef5ce0f2f1521a7250e4311728ed93a) |
| xunit 2.9.3, xunit.runner.visualstudio 3.1.4 | Apache-2.0 · [xUnit](https://github.com/xunit/xunit/tree/9712244020d385955d33136b3fe3e87de43539cd), [runner](https://github.com/xunit/visualstudio.xunit/tree/50e68bbb8b9ddd4b1bbb95d062b62010caf99909) |
| pnpm 10.30.3, dependency-cruiser 16.10.4 | MIT · [pnpm](https://github.com/pnpm/pnpm), [dependency-cruiser](https://github.com/sverweij/dependency-cruiser) |
| TypeScript 5.9.3 | Apache-2.0 · [source](https://github.com/microsoft/TypeScript) |
| react and react-dom 19.3.1, @types/react 19.3.4, @types/react-dom 19.3.0 | MIT · [React](https://github.com/facebook/react), [DefinitelyTyped](https://github.com/DefinitelyTyped/DefinitelyTyped) |
| framer-motion 12.43.0, tailwindcss and @tailwindcss/vite 4.3.5 | MIT · [Motion](https://github.com/motiondivision/motion), [Tailwind](https://github.com/tailwindlabs/tailwindcss) |
| lucide-react 0.487.0 | ISC and retained upstream icon notices · [source](https://github.com/lucide-icons/lucide) |
| vite 6.4.6, @vitejs/plugin-react 4.7.0 | MIT · [Vite](https://github.com/vitejs/vite), [React plugin](https://github.com/vitejs/vite-plugin-react) |

Before publishing binaries, archive the matching Axis source, build scripts, covered third-party source archives, redistribution terms and required notices alongside the download. Verify the actual runtime and compiler versions and the Microsoft redistribution conditions for that build. This inventory alone does not grant distribution rights.
