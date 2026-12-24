[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$InstallDirectory = $PSScriptRoot,
    [switch]$IncludeHost
)
$ErrorActionPreference = 'Stop'

function Get-LogonCommand([string]$FileName, [string]$Arguments) {
    $path = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath(
        (Join-Path $InstallDirectory $FileName))
    if ($path -notmatch '^[A-Za-z]:\\' -or $path.Substring(2).Contains(':') -or
        [IO.DriveInfo]::new($path.Substring(0, 3)).DriveType -notin 'Fixed','Removable') {
        throw "Expected a local path for $FileName"
    }
    $exe = [IO.FileInfo]::new($path)
    if (!$exe.Exists) { throw "Missing $FileName" }
    # Inspect the original path, including junctions above the install directory.
    for ($item = $exe; $null -ne $item; $item = $parent) {
        if ([IO.File]::GetAttributes($item.FullName) -band [IO.FileAttributes]::ReparsePoint) {
            throw "Reparse point in executable path: $($item.FullName)"
        }
        if ($item -is [IO.FileInfo]) { $parent = $item.Directory } else { $parent = $item.Parent }
    }
    $command = '"{0}"{1}' -f $exe.FullName, $Arguments
    if ($command.Length -gt 260) { throw 'Run command exceeds 260 characters' }
    return $command
}

# Validate both paths before the first registry change.
$entries = [ordered]@{ UniHubSessionAgent = Get-LogonCommand 'UniHub.SessionAgent.exe' '' }
if ($IncludeHost) { $entries.UniHubHost = Get-LogonCommand 'UniHub.Host.exe' ' --minimized' }
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
foreach ($entry in $entries.GetEnumerator()) {
    if ($PSCmdlet.ShouldProcess("$key\$($entry.Key)", "Start $($entry.Value) at current user logon")) {
        if (!(Test-Path -LiteralPath $key)) { New-Item -Path $key | Out-Null }
        New-ItemProperty -LiteralPath $key -Name $entry.Key -PropertyType String -Value $entry.Value -Force | Out-Null
        # Avoid starting the same Host twice after upgrading an older package.
        if ($entry.Key -eq 'UniHubHost' -and
            (Get-Item -LiteralPath $key).GetValue('UniHub') -eq ($entry.Value -replace ' --minimized$','') -and
            $PSCmdlet.ShouldProcess("$key\UniHub", 'Remove duplicate legacy logon entry')) {
            Remove-ItemProperty -LiteralPath $key -Name 'UniHub'
        }
    }
}
