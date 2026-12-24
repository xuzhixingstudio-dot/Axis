[CmdletBinding(SupportsShouldProcess)]
param([switch]$AgentOnly)
$ErrorActionPreference = 'Stop'

# Uninstallation never follows executable paths, even if the package was moved.
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (!(Test-Path -LiteralPath $key)) { return }
$run = Get-Item -LiteralPath $key
$names = @('UniHubSessionAgent')
if (!$AgentOnly) {
    $names += 'UniHubHost'
    # Older packages registered a quoted host path with no arguments.
    if ($run.GetValue('UniHub') -match '^"[A-Za-z]:\\[^"]*\\UniHub\.Host\.exe"$') { $names += 'UniHub' }
}
foreach ($name in $names) {
    if ($run.GetValueNames() -contains $name -and
        $PSCmdlet.ShouldProcess("$key\$name", 'Remove current user logon entry')) {
        Remove-ItemProperty -LiteralPath $key -Name $name
    }
}
