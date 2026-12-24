#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param()
$ErrorActionPreference = 'Stop'
$exe = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'UniHub\UniHub.Daemon.exe'
$service = Get-CimInstance Win32_Service -Filter "Name='UniHubDaemon'"
if (!$service) { return }
if ($service.PathName -ne ('"{0}"' -f $exe)) { throw 'Unexpected Axis service path' }
if ($PSCmdlet.ShouldProcess($exe, 'Stop and unregister Axis service, keeping all files')) {
    Stop-Service -Name UniHubDaemon -ErrorAction Stop
    & (Join-Path ([Environment]::SystemDirectory) 'sc.exe') delete UniHubDaemon
    if ($LASTEXITCODE -ne 0) { throw "sc.exe delete failed ($LASTEXITCODE)" }
}
