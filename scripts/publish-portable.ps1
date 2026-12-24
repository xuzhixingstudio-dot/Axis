[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot ("..\exports\{0}-Axis-win-x64" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))),
    [switch]$InstallerPayload
)
$ErrorActionPreference = 'Stop'

# Never reuse or clean an existing release. Only promote a fully checked staging directory.
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $destination) { throw "Output already exists: $destination" }
$stage = "$destination.$([guid]::NewGuid().ToString('N')).partial"
[IO.Directory]::CreateDirectory($stage) | Out-Null
$projects = 'UniHub.Daemon','UniHub.SessionAgent','UniHub.Host'
if ($InstallerPayload) { $projects += 'UniHub.SetupHelper' }
foreach ($name in $projects) {
    $project = Join-Path $PSScriptRoot "..\src\$name\$name.csproj"
    $targetDir = & dotnet publish $project -c Release -r win-x64 --self-contained true -o $stage -p:DebugType=None -p:DebugSymbols=false -getProperty:TargetDir
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $name ($LASTEXITCODE): $targetDir" }
    if ($name -eq 'UniHub.Host') {
        if (!(Test-Path -LiteralPath (Join-Path $stage 'protocols/firmware/catalog.json') -PathType Leaf)) {
            throw 'Host publish is missing protocols/firmware/catalog.json'
        }
        foreach ($adapter in 'UniHub.Adapter.LogitechHidpp','UniHub.Adapter.QmkVia','UniHub.Adapter.BoardRgbVendors','UniHub.Adapter.GenericGpu') {
            if (!(Test-Path -LiteralPath "$PSScriptRoot/../src/adapters/$adapter/$adapter.csproj")) { continue }
            foreach ($file in "$adapter.dll","$adapter/manifest.json") {
                if (!(Test-Path -LiteralPath (Join-Path $stage $file) -PathType Leaf)) { throw "Missing $file" }
            }
        }
        # WinUI generates the app PRI in TargetDir but omits it from publish output.
        Get-ChildItem -LiteralPath $targetDir -File -Filter '*.pri' |
            Copy-Item -Destination $stage -Force
    }
}
foreach ($name in $projects) {
    if (!(Test-Path -LiteralPath (Join-Path $stage "$name.exe") -PathType Leaf)) { throw "Missing $name.exe" }
}
foreach ($script in 'register-autostart.ps1','unregister-autostart.ps1') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination $stage
}
# Host publishes the SVG and ICO files under assets/brand. The shared installer
# gate verifies the complete set. Never package local device photos.
$art = Join-Path $PSScriptRoot '..\assets\devices'
if (Test-Path -LiteralPath $art -PathType Container) {
    if ((Get-Item -LiteralPath $art).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked asset folder: $art" }
    $target = [IO.Directory]::CreateDirectory((Join-Path $stage 'assets\devices'))
    foreach ($file in Get-ChildItem -LiteralPath $art -File) {
        if ($file.Name -ne 'monitor.json') { continue }
        if ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked asset: $file" }
        Copy-Item -LiteralPath $file.FullName -Destination $target.FullName
    }
}
foreach ($name in 'LICENSE','THIRD_PARTY_NOTICES.md','protocols/LICENSE') {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../$name") -Destination (Join-Path $stage $name) -Force
}
# Keep the daemon's runtime files at the root and mirror them in the protocol distribution.
$pawnio = [IO.Directory]::CreateDirectory((Join-Path $stage 'protocols/pawnio'))
foreach ($name in 'SmbusPIIX4.bin','PawnIO.Modules.LICENSE') {
    Copy-Item -LiteralPath (Join-Path $stage $name) -Destination $pawnio.FullName
}
# Retain the original EULA and notices from the exact restored packages.
$assets = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/UniHub.Host/obj/project.assets.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$licenses = [IO.Directory]::CreateDirectory((Join-Path $stage 'licenses'))
foreach ($component in 'WinUI','Base') {
    $package = $assets.libraries.PSObject.Properties | Where-Object Name -Like "Microsoft.WindowsAppSDK.$component/*"
    if (!$package) { throw "Missing Windows App SDK $component package" }
    foreach ($file in 'license.txt','NOTICE.txt') {
        $source = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object {
            Join-Path (Join-Path $_ $package.Value.path) $file
        } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
        if (!$source) { throw "Missing $component $file" }
        Copy-Item -LiteralPath $source -Destination (Join-Path $licenses.FullName "$component-$file")
    }
}
if ($InstallerPayload) {
    foreach ($script in 'install-daemon.ps1','uninstall-daemon.ps1') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $script) -Destination $stage
    }
    $files = 'UniHub.SetupHelper.exe','UniHub.SetupHelper.dll','UniHub.SetupHelper.runtimeconfig.json',
        'UniHub.SetupHelper.deps.json','install-daemon.ps1','uninstall-daemon.ps1'
    $files | ForEach-Object {
        "$((Get-FileHash -LiteralPath (Join-Path $stage $_) -Algorithm SHA256).Hash)  $_"
    } | Set-Content -LiteralPath (Join-Path $stage 'UniHub.SetupHelper.sha256') -Encoding Ascii
}
# One gate for both formats, including pinned modules, Win2D, PRI, licenses and forbidden files.
& (Join-Path $PSScriptRoot 'build-installer.ps1') -ValidateOnly $stage -InstallerPayload:$InstallerPayload
[IO.Directory]::Move($stage, $destination)
if ($InstallerPayload) { Write-Output "Installer payload: $destination" }
else { Write-Output "Portable package: $destination" }
