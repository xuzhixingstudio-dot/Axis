#requires -Version 7.4
<#
.SYNOPSIS
检查 USBPcap 的驱动和命令行工具。默认只读，不运行安装器、不重启、不重置 USB。
.EXAMPLE
pwsh -File scripts/install-usbpcap.ps1 -Prepare -WhatIf
.EXAMPLE
pwsh -File scripts/install-usbpcap.ps1 -Prepare -Directory "$HOME\Downloads"
.DESCRIPTION
-Prepare 仅下载官方安装包并检查签名。按 https://desowin.org/usbpcap/ 说明，
安装后需要重启，请在安排好维护时间后自行核实签名和系统兼容性，再决定是否安装。
#>
[CmdletBinding(SupportsShouldProcess)]
param([switch]$Prepare, [string]$Directory = (Join-Path $HOME 'Downloads'))

$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw '此脚本仅适用于 Windows。' }
$driver = Get-CimInstance Win32_SystemDriver -Filter "Name='USBPcap'"
$command = @(
    foreach ($folder in 'USBPcap','Wireshark','Wireshark\extcap') {
        $file = Join-Path $env:ProgramFiles "$folder\USBPcapCMD.exe"
        if (Test-Path -LiteralPath $file -PathType Leaf) { $file }
    }
    (Get-Command USBPcapCMD.exe -CommandType Application -ErrorAction SilentlyContinue).Source
) | Where-Object { $_ } | Select-Object -First 1
$package = 'USBPcapSetup-1.5.4.0.exe'
$url = "https://github.com/desowin/usbpcap/releases/download/1.5.4.0/$package"
[pscustomobject]@{
    Driver = $driver.State ?? 'NotInstalled'
    Command = $command
    DriverAndToolPresent = [bool]($driver.State -eq 'Running' -and $command)
    Installer = $url
    RestartRequiredAfterInstall = $true
}
if (!$Prepare) { return }
if ($driver) { Write-Warning '已检测到驱动，跳过安装包准备。'; return }
$path = Join-Path $Directory $package
if (!$PSCmdlet.ShouldProcess($path, '下载官方安装包并检查签名，不启动安装器')) { return }
if (Test-Path -LiteralPath $path) { throw '目标已存在，拒绝覆盖。' }
Invoke-WebRequest -Uri $url -OutFile $path
$signature = Get-AuthenticodeSignature -LiteralPath $path
if ($signature.Status -ne 'Valid') { throw "签名验证未通过，禁止运行 $path" }
[pscustomobject]@{Path=$path; Publisher=$signature.SignerCertificate.Subject; SHA256=(Get-FileHash -LiteralPath $path).Hash}
