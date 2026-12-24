# PowerShell 7. Offline only. Never download, sign, or submit a package.
[CmdletBinding()]
param(
    [string]$Version,
    [string]$InstallerUrl,
    [string]$InstallerSha256,
    [string]$OutputDir,
    [ValidateSet('1.6.0','1.9.0')][string]$ManifestVersion = '1.9.0',
    [switch]$Check,
    [switch]$Strict
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$templates = Join-Path $PSScriptRoot '../packaging/winget'
$id = 'XuzhixingStudio.Axis'
$files = @("$id.yaml", "$id.installer.yaml", "$id.locale.en-US.yaml", "$id.locale.zh-CN.yaml")
$installer = $files[1]
$tokens = @('__VERSION__','__INSTALLER_URL__','__INSTALLER_SHA256__')
$supplied = @('Version','InstallerUrl','InstallerSha256').Where({ $PSBoundParameters.ContainsKey($_) })
if ($supplied.Count -notin 0,3) { throw 'Supply Version, InstallerUrl and InstallerSha256 together.' }

function Assert-Release([string]$v, [string]$url, [string]$sha) {
    if ($v -cnotmatch '\A[0-9]+\.[0-9]+\.[0-9]+\z' -or $v.Length -gt 128) { throw 'Invalid Version.' }
    if ($url -match '/download/.*(?:(?:mac|pc)\d{2}|__(?:VERSION|INSTALLER_URL|INSTALLER_SHA256)__)' -or
        $url -cnotmatch '\Ahttps://github\.com/xuzhixingstudio-dot/Axis/releases/download/[A-Za-z0-9_-][A-Za-z0-9._-]*/[A-Za-z0-9_-][A-Za-z0-9._-]*\.[eE][xX][eE]\z' -or $url.Length -gt 2048) {
        throw 'Invalid public Axis InstallerUrl.'
    }
    if ($sha -cnotmatch '\A[0-9a-fA-F]{64}\z') { throw 'Invalid InstallerSha256.' }
}

function Read-Set([string]$dir) {
    $entries = @(Get-ChildItem -LiteralPath $dir -Force)
    if ($entries.Count -ne 4) { throw 'Expected exactly four manifests.' }
    $set = @{}
    foreach ($entry in $entries) {
        if ($entry.Name -cnotin $files -or $entry.PSIsContainer -or $entry.LinkType) { throw 'Unexpected manifest entry.' }
        $set[$entry.Name] = [IO.File]::ReadAllText($entry.FullName, [Text.UTF8Encoding]::new($false,$true)).Replace("`r`n","`n")
    }
    return $set
}

$types = 'version','installer','defaultLocale','locale'
# Only this small, ordered subset of YAML is accepted. No comments, aliases,
# duplicate keys, extra fields, alternate sources or arbitrary switch strings.
function Assert-Template($set) {
    $header = "PackageIdentifier: $id`nPackageVersion: __VERSION__`n"
    $bodies = @(
        'DefaultLocale: en-US'
        @'
InstallerType: inno
Scope: machine
MinimumOSVersion: 10.0.22000.0
UpgradeBehavior: install
InstallerSwitches:
  Silent: /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
  SilentWithProgress: /SILENT /SUPPRESSMSGBOXES /NORESTART
Installers:
  - Architecture: x64
    InstallerUrl: __INSTALLER_URL__
    InstallerSha256: __INSTALLER_SHA256__
'@
        foreach ($lang in 'en-US','zh-CN') {
            $name = if ($lang -eq 'en-US') { 'Axis' } else { '执一 (Axis)' }
            $description = if ($lang -eq 'en-US') { 'Manage desktop peripherals, displays and hardware sensors on Windows 11.' }
                           else { '在 Windows 11 上管理桌面外设、显示器和硬件传感器。' }
            @"
PackageLocale: $lang
Publisher: Xuzhixing Studio
PackageName: $name
PackageUrl: https://github.com/xuzhixingstudio-dot/Axis
License: GPL-3.0-or-later
LicenseUrl: https://github.com/xuzhixingstudio-dot/Axis/blob/main/LICENSE
ShortDescription: $description
"@
        }
    )
    for ($i = 0; $i -lt 4; $i++) {
        $expected = "$header$($bodies[$i])`nManifestType: $($types[$i])`nManifestVersion: 1.9.0`n"
        if (!$set[$files[$i]].Equals($expected.Replace("`r`n","`n"))) { throw "Invalid template: $($files[$i])" }
    }
}

$source = Read-Set $templates
Assert-Template $source
if (!$OutputDir) {
    $OutputDir = if ($Check) { $templates } else { Join-Path $PSScriptRoot '../temp/winget' }
}
if ($Check) {
    $actual = Read-Set $OutputDir
    if (!$supplied.Count) {
        $Version = [regex]::Match($actual[$installer], '(?m)^PackageVersion: (.+)$').Groups[1].Value
        $InstallerUrl = [regex]::Match($actual[$installer], '(?m)^    InstallerUrl: (.+)$').Groups[1].Value
        $InstallerSha256 = [regex]::Match($actual[$installer], '(?m)^    InstallerSha256: (.+)$').Groups[1].Value
    }
    if (!$PSBoundParameters.ContainsKey('ManifestVersion') -and $actual[$installer].EndsWith("ManifestVersion: 1.6.0`n")) {
        $ManifestVersion = '1.6.0'
    }
} elseif (!$supplied.Count) {
    $Version, $InstallerUrl, $InstallerSha256 = $tokens
}
$isTemplate = $Version -ceq $tokens[0] -and $InstallerUrl -ceq $tokens[1] -and $InstallerSha256 -ceq $tokens[2]
if ($isTemplate) {
    if ($Strict -or $supplied.Count) { throw 'Unresolved release placeholders.' }
} else {
    Assert-Release $Version $InstallerUrl $InstallerSha256
}
if (!$Check) {
    if ((Test-Path -LiteralPath $OutputDir) -and @(Get-ChildItem -LiteralPath $OutputDir -Force).Count) {
        throw 'Use an empty output directory.'
    }
    $dest = New-Item -ItemType Directory -Path $OutputDir -Force
}
for ($i = 0; $i -lt $files.Count; $i++) {
    $file = $files[$i]
    $rendered = $source[$file].Replace('ManifestVersion: 1.9.0',"ManifestVersion: $ManifestVersion").
        Replace($tokens[1],$InstallerUrl).Replace($tokens[2],$InstallerSha256).Replace($tokens[0],$Version)
    if (!$isTemplate) {
        # winget validate requires a matching schema header for a warning-free exit.
        $rendered = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$($types[$i]).$ManifestVersion.schema.json`n$rendered"
    }
    if ($Check) {
        if (!$rendered.Equals($actual[$file])) { throw "Invalid manifest: $file" }
    } else {
        [IO.File]::WriteAllText((Join-Path $dest.FullName $file), $rendered, [Text.UTF8Encoding]::new($false))
    }
}
Write-Output "Axis: 4 manifests OK (schema $ManifestVersion, version $Version)."
