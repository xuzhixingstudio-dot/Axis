#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName = 'Build')]
param(
    # Check an existing directory without publishing, compiling or launching any binaries.
    [Parameter(Mandatory, ParameterSetName = 'Validate')]
    [string]$ValidateOnly,
    [Parameter(ParameterSetName = 'Validate')]
    [switch]$InstallerPayload
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$iss = Join-Path $root 'installer\UniHub.iss'

function Assert-UniHubPayload([string]$Directory) {
    $folder = Get-Item -LiteralPath $Directory -Force
    if (!$folder.PSIsContainer -or ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a plain package directory: $Directory"
    }
    $setupFiles = 'UniHub.SetupHelper.exe','UniHub.SetupHelper.dll','UniHub.SetupHelper.runtimeconfig.json',
        'UniHub.SetupHelper.deps.json','install-daemon.ps1','uninstall-daemon.ps1'
    $manifest = 'UniHub.SetupHelper.sha256'
    $count = 0
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($folder.FullName)
    while ($pending.Count) {
        foreach ($item in Get-ChildItem -LiteralPath $pending.Pop() -Force) {
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                $item.Name -match '^(InpOutx64|RAMSPDToolkit|HAWK)|WinRing0|MsIo|NTIOLib|WebView2|\.pdb$') {
                throw "Forbidden installer artifact: $($item.FullName)"
            }
            if (($item.Name -match '^UniHub\.SetupHelper' -or $item.Name -in 'install-daemon.ps1','uninstall-daemon.ps1') -and
                (!$InstallerPayload -or $item.PSIsContainer -or $item.DirectoryName -ne $folder.FullName -or
                 ($item.Name -cnotin $setupFiles -and $item.Name -cne $manifest))) {
                throw "Unexpected setup artifact: $item"
            }
            if ($item.PSIsContainer) { $pending.Push($item.FullName) }
            else { $count++ }
        }
    }
    $required = @('protocols/firmware/catalog.json','UniHub.Host.pri','hostfxr.dll','hostpolicy.dll','coreclr.dll','Microsoft.ui.xaml.dll',
        'Microsoft.Graphics.Canvas.dll','Microsoft.Graphics.Canvas.Interop.dll',
        'Microsoft.WindowsAppRuntime.dll','System.Windows.Forms.dll','UniHub.Adapter.PlatformSensors.dll')
    foreach ($name in 'UniHub.Host','UniHub.Daemon','UniHub.SessionAgent') {
        foreach ($suffix in '.exe','.dll','.runtimeconfig.json','.deps.json') {
            $required += $name + $suffix
        }
    }
    $brand = @('axis.ico','axis-appicon.svg','axis-mark-light.svg','axis-mark-dark.svg',
        'axis-tray-light.ico','axis-tray-dark.ico','axis-tray-light-16px.svg','axis-tray-light-24px.svg',
        'axis-tray-dark-16px.svg','axis-tray-dark-24px.svg')
    foreach ($name in $brand) {
        $file = Join-Path $Directory "assets/brand/$name"
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or !(Get-Item -LiteralPath $file).Length -or
            (Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root "assets/brand/$name")).Hash) {
            throw "Missing or changed brand asset: $name"
        }
    }
    foreach ($item in Get-ChildItem -LiteralPath (Join-Path $Directory 'assets/brand') -Force) {
        if ($item.Name -cnotin $brand) { throw "Unexpected brand asset: $item" }
    }
    $art = Join-Path $Directory 'assets/devices'
    if (Test-Path -LiteralPath $art -PathType Container) {
        foreach ($asset in Get-ChildItem -LiteralPath $art -Force) {
            if ($asset.PSIsContainer) { throw "Unexpected device directory: $asset" }
            if (!$asset.Length) { throw "Missing or empty installer dependency: $asset" }
            # Only the optional monitor geometry may ship.
            $original = Join-Path $root "assets/devices/$($asset.Name)"
            if ($asset.Name -cne 'monitor.json' -or !(Test-Path -LiteralPath $original -PathType Leaf) -or
                (Get-FileHash -LiteralPath $asset.FullName).Hash -ne (Get-FileHash -LiteralPath $original).Hash) {
                throw "Unexpected or changed device asset: $asset"
            }
        }
    }
    if ($InstallerPayload) { $required += $setupFiles + $manifest }
    foreach ($name in $required) {
        $file = Join-Path $Directory $name
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or !(Get-Item -LiteralPath $file).Length) {
            throw "Missing or empty installer dependency: $file"
        }
    }
    if ($InstallerPayload) {
        $lines = @(Get-Content -LiteralPath (Join-Path $Directory $manifest) -Encoding Ascii)
        if ($lines.Count -ne $setupFiles.Count) { throw 'Invalid setup manifest' }
        foreach ($name in $setupFiles) {
            $hash = (Get-FileHash -LiteralPath (Join-Path $Directory $name) -Algorithm SHA256).Hash
            if ("$hash  $name" -cnotin $lines -or ($name.EndsWith('.ps1') -and
                $hash -ne (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name)).Hash)) {
                throw "Changed setup dependency: $name"
            }
        }
    }
    & (Join-Path $PSScriptRoot 'validate-protocols.ps1') -Directory $Directory
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $Directory 'SmbusPIIX4.bin')).Hash -ne
        '91F9B4B1C39E3D399CE48477A89D8F6BD3E58A2241064A4DAEC3A1513DFF56E5') {
        throw 'Unexpected SmbusPIIX4 module'
    }
    $lhm = Join-Path $Directory 'LibreHardwareMonitorLib.dll'
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $lhm).Hash -ne
        '984B539048880D37257A5EDEAB36378152C54943069F400D68A34565292D35DA') {
        throw 'Unexpected LHM binary'
    }
    foreach ($name in 'LICENSE','THIRD_PARTY_NOTICES.md','protocols/LICENSE','PawnIO.Modules.LICENSE') {
        $source = if ($name -eq 'PawnIO.Modules.LICENSE') { "protocols/pawnio/$name" } else { $name }
        $file = Join-Path $Directory $name
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or !(Get-Item -LiteralPath $file).Length -or
            (Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root $source)).Hash) {
            throw "Missing or changed license file: $name"
        }
    }
    foreach ($name in 'SmbusPIIX4.bin','PawnIO.Modules.LICENSE') {
        $copy = Join-Path $Directory "protocols/pawnio/$name"
        if (!(Test-Path -LiteralPath $copy -PathType Leaf) -or
            (Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath (Join-Path $Directory $name)).Hash) {
            throw "Missing or changed PawnIO protocol file: $name"
        }
    }
    $hosts = if ($InstallerPayload) { 4 } else { 3 }
    Write-Output "Payload OK: $count files, $hosts apphosts, Win2D and interop, pinned LHM and SmbusPIIX4 SHA-256, 0 forbidden artifacts."
}

function Assert-UniHubRecipe {
    $recipe = Get-Content -Raw -LiteralPath $iss -Encoding UTF8
    foreach ($required in 'AppId=UniHub','AppName=Axis','AppVersion={#AppVersion}','PrivilegesRequired=admin','DefaultDirName={autopf}\UniHub',
        'SetupIconFile=..\assets\brand\axis.ico','UninstallDisplayIcon={app}\UniHub.Host.exe',
        'ArchitecturesInstallIn64BitMode=x64os','OutputBaseFilename=Axis-Setup-{#AppVersion}','DiskSpanning=no',
        'Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs',
        'Name: "service"; Description: "{cm:Service}"; Flags: unchecked checkedonce; Check: not DaemonInstalled',
        'Name: "removeservice"; Description: "{cm:RemoveService}"; Flags: unchecked dontinheritcheck; Check: CanRemoveDaemon',
        'Name: "agent";','{commonstartup}\UniHub SessionAgent.lnk',
        'Name: "{commonprograms}\{cm:Demo}"; Filename: "{app}\UniHub.Host.exe"; Parameters: "--mode=mock"',
        'Flags: postinstall nowait skipifsilent runasoriginaluser unchecked',
        'Name: "{commonstartup}\Axis SessionAgent"; Filename: "{app}\UniHub.SessionAgent.exe"',
        'install-daemon.ps1','uninstall-daemon.ps1','usUninstall','UniHubSessionAgent',
        'ChineseSimplified.isl','Default.isl','PrepareToInstall','-PrepareUpgrade','-VerifySetup {#SetupDigest}') {
        if (!$recipe.Contains($required)) { throw "Missing UniHub.iss directive: $required" }
    }
    foreach ($script in 'install-daemon.ps1','uninstall-daemon.ps1') {
        if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot $script) -PathType Leaf)) { throw "Missing $script" }
    }
    Write-Output "UniHub.iss static checks OK: Axis-Setup, protected x64 target, recursive payload, opt-in service, demo shortcut, original-user launch, logon tasks, uninstall."
}

function Find-InnoCompiler {
    if ($env:OS -ne 'Windows_NT') { return }
    $registered = @{}
    $candidates = @(
        Get-Command ISCC.exe -CommandType Application -All -ErrorAction SilentlyContinue | ForEach-Object Source
        foreach ($base in @(${env:ProgramFiles(x86)}, $env:ProgramFiles, "$env:LOCALAPPDATA\Programs")) {
            if ($base) { Join-Path $base 'Inno Setup 6\ISCC.exe' }
        }
        foreach ($key in 'HKLM:\Software\Wow6432Node','HKLM:\Software','HKCU:\Software') {
            $entry = "$key\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1"
            $install = Get-ItemProperty -LiteralPath $entry -ErrorAction SilentlyContinue
            if ($install.InstallLocation) {
                $exe = Join-Path $install.InstallLocation 'ISCC.exe'
                $registered[$exe] = $install.DisplayVersion -as [version]
                $exe
            }
        }
    )
    foreach ($path in $candidates | Select-Object -Unique) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $version = (Get-Item -LiteralPath $path).VersionInfo
            if ($version.FileMajorPart -eq 6 -and $version.FileMinorPart -ge 3) { return $path }
            # Inno 6.7.3 reports 0.0.0.0. Only trust the matching installation's version.
            $fallback = $registered[$path]
            if ($version.FileMajorPart -eq 0 -and $fallback.Major -eq 6 -and $fallback.Minor -ge 3) { return $path }
            Write-Warning "Unsupported ISCC.exe ($($version.FileVersion)): $path"
        }
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Validate') {
    Assert-UniHubPayload $ValidateOnly
    Assert-UniHubRecipe
    return
}

$compiler = Find-InnoCompiler
if (!$compiler) { throw 'Inno Setup 6.3+ ISCC.exe not found. Install JRSoftware.InnoSetup with ChineseSimplified.isl.' }
$version = ([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.VersionPrefix
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Invalid VersionPrefix: $version" }
$output = Join-Path $root ("exports\{0}-installer" -f (Get-Date -Format 'yyyy-MM-dd'))
$base = "Axis-Setup-$version-$(Get-Date -Format 'HHmmssfff')"
$setup = Join-Path $output "$base.exe"
if (Test-Path -LiteralPath $setup) { throw "Output already exists: $setup" }
$payload = Join-Path $root ("temp\installer-" + [guid]::NewGuid().ToString('N'))
& (Join-Path $PSScriptRoot 'publish-portable.ps1') -OutputDirectory $payload -InstallerPayload
$digest = (Get-FileHash -LiteralPath (Join-Path $payload 'UniHub.SetupHelper.sha256')).Hash
[IO.Directory]::CreateDirectory($output) | Out-Null
& $compiler "/DPayloadDir=$payload" "/DSetupDigest=$digest" "/DAppVersion=$version" "/O$output" "/F$base" $iss
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
$size = (Get-Item -LiteralPath $setup).Length
if ($size -le 0) { throw 'Empty installer' }
$signature = Get-AuthenticodeSignature -LiteralPath $setup
Write-Output "Installer: $setup ($size bytes), SHA256=$((Get-FileHash -LiteralPath $setup).Hash), Authenticode=$($signature.Status)"
if ($signature.Status -eq 'NotSigned') { Write-Warning 'Unsigned build. No signing certificate was supplied.' }
elseif ($signature.Status -ne 'Valid') { throw "Invalid installer signature: $($signature.Status)" }
