# Contributing to Axis (执一)

## Architecture and naming

[Axis (执一)](https://github.com/xuzhixingstudio-dot/Axis) uses a WinUI desktop host, a user-session agent and an optional privileged Windows service. They share typed contracts and communicate through role-specific named pipes.

The public name is **Axis（执一）**. Keep the original `UniHub` identifiers in C# projects, namespaces and binaries, the `UniHubDaemon` service, the `UniHub.UI.v1` and `UniHub.Agent.v1` pipes, `%LocalAppData%\UniHub` and `C:\Program Files\UniHub`. This preserves binary compatibility, existing settings and in-place upgrades.

## First 15 minutes

1. **Minutes 0–5.** Use a stable .NET 10 SDK, PowerShell 7.4+ and Git. Windows 11 x64 is required for the native desktop. For the Web reference use Node.js 24 and pnpm 10.30.3. Choose a fresh checkout and keep local device data out of it.
2. **Minutes 5–10.** Check the data and build the part you need. Allow extra time for the initial package download.

   ```powershell
   pwsh -NoProfile -File scripts/validate-protocols.ps1
   # Windows, standard user
   dotnet build UniHub.sln -c Release
   dotnet test UniHub.sln -c Release --no-build -m:1
   .\src\UniHub.Host\bin\Release\net10.0-windows10.0.26100.0\win-x64\UniHub.Host.exe --mode=mock
   ```

   On macOS or Linux use `pwsh -NoProfile -File scripts/test-cross-platform.ps1`. It builds [the filtered solution](UniHub.CrossPlatform.slnf) and runs the portable tests. The script names the cases that require WinUI output or the Windows x64 hardware assembly. For compilation alone use `dotnet build UniHub.CrossPlatform.slnf -c Release`. Windows CI runs the full solution without a filter.

3. **Minutes 10–15.** Try a local read-only [device pack](docs/OPEN_SOURCE_PACK_SPEC.md) or run the Web sandbox with `pnpm install --frozen-lockfile` and `pnpm dev`. Before a Web PR run `pnpm typecheck`, `pnpm check:deps`, `pnpm test` and `pnpm build`. The Web sandbox is a reference implementation. Production uses WinUI.

## Clean-room protocol work

Cite a public specification, its version and license, or observations from devices you are authorized to use. Record the connection, interface, lengths and observed behavior. Keep identifying bytes, account data, proprietary source, extracted firmware, product images and signing material out of the repository. When independent implementation is needed, one contributor documents observable behavior and another implements from that specification. Preserve the source trail and test vectors. Unclear rights should be resolved before submitting material.

Prefer a small MIT identification pack for an existing family. Optional `colorways[].labelEn` supplements the original label. Never claim verification based on a family match. New operations belong in reviewed adapters. Keep codecs free of I/O and keep UI logic capability-driven. Follow the [UI guide](docs/UI_CAPABILITY_GUIDE.md) and [safety policy](SECURITY.md).

Describe your baseline, intended change, observed readback, recovery and remaining limits. Separate simulations, hardware reads and hardware writes. Include negative cases and do not repeat risky writes to obtain evidence. Contributions must be licensable under the [project license](LICENSE) or the [pack license](protocols/LICENSE) as applicable. Follow the [code of conduct](CODE_OF_CONDUCT.md).

## Packaging on Windows

Use PowerShell 7.4+ from a clean checkout. Run `./scripts/publish-portable.ps1 -OutputDirectory temp/portable` once per new output folder. Validate with `./scripts/build-installer.ps1 -ValidateOnly temp/portable`. For a fresh installer, use Inno Setup 6.3+ (6.x) with ChineseSimplified.isl and run `./scripts/build-installer.ps1`. It stages another payload and writes a versioned, timestamped EXE in `exports/`. Static validation never compiles, signs or installs anything.

Before distribution test both languages, clean install, upgrade with Host and service running, service deselection, failure to stop, uninstall and preservation of user packs and artwork. Verify signatures and [third-party distribution terms](THIRD_PARTY_NOTICES.md) separately.
