#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([string]$SourceDir, [switch]$PrepareUpgrade, [switch]$StartAfterInstall,
    [ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$VerifySetup)
$ErrorActionPreference = 'Stop'

# Deploy the reviewed x64 release as administrator first. Never point LocalSystem at a worktree.
$root = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'UniHub'
$exe = Join-Path $root 'UniHub.Daemon.exe'
$sc = Join-Path ([Environment]::SystemDirectory) 'sc.exe'
$trusted = @('S-1-5-18', 'S-1-5-32-544', 'S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464')
# Include GENERIC_WRITE and GENERIC_ALL before generic rights mapping.
$mutation = [int][Security.AccessControl.FileSystemRights]'Write, Delete, DeleteSubdirectoriesAndFiles, ChangePermissions, TakeOwnership' -bor 0x50000000
function Assert-ProtectedDeployment([System.IO.FileSystemInfo]$Item) {
    if ($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point: $Item" }
    if ($Item.Name -match '^(InpOutx64|RAMSPDToolkit|HAWK)|WinRing0|MsIo|NTIOLib|WebView2|\.pdb$') { throw "Forbidden driver artifact: $Item" }
    $acl = Get-Acl -LiteralPath $Item.FullName
    if ($trusted -notcontains $acl.GetOwner([Security.Principal.SecurityIdentifier]).Value) {
        throw "Untrusted owner: $Item"
    }
    if ($null -eq [Security.AccessControl.RawSecurityDescriptor]::new($acl.Sddl).DiscretionaryAcl) {
        throw "Missing ACL: $Item"
    }
    foreach ($rule in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq 'Allow' -and ([int]$rule.FileSystemRights -band $mutation) -and
            !($rule.PropagationFlags -band [Security.AccessControl.PropagationFlags]::InheritOnly) -and
            $trusted -notcontains $rule.IdentityReference.Value) { throw "Unsafe write permissions: $Item" }
    }
    if ($Item.PSIsContainer) {
        foreach ($child in Get-ChildItem -LiteralPath $Item.FullName -Force) { Assert-ProtectedDeployment $child }
    }
}
for ($parent = [IO.Directory]::GetParent($root); $null -ne $parent; $parent = $parent.Parent) {
    if ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Reparse point: $parent" }
}
if ($PrepareUpgrade) {
    # Only the protected, fixed installation is eligible. Never execute the old scripts.
    if (Test-Path -LiteralPath $root) {
        Assert-ProtectedDeployment (Get-Item -LiteralPath $root -Force)
        if (!(Test-Path -LiteralPath (Join-Path $root 'UniHub.Host.exe') -PathType Leaf) -and
            @(Get-ChildItem -LiteralPath $root -Force).Count) { throw 'Unrelated installation directory' }
    }
    $service = Get-CimInstance Win32_Service -Filter "Name='UniHubDaemon'"
    if ($service) {
        if ($service.PathName -ne ('"{0}"' -f $exe) -or $service.StartName -ne 'LocalSystem' -or
            $service.StartMode -ne 'Auto' -or !(Test-Path -LiteralPath $exe -PathType Leaf)) {
            throw 'Refusing to take over a different service'
        }
        # SCM stop runs the daemon shutdown path. Do not kill it or overwrite files on timeout.
        $controller = Get-Service UniHubDaemon
        if ($controller.Status -ne 'Stopped') {
            if ($controller.Status -ne 'StopPending') { $controller.Stop() }
            $controller.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(45))
        }
        $controller.Dispose()
    }
    # The agent owns an invisible top-level window. CloseMainWindow alone misses it.
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class UniHubClose {
    private delegate bool Callback(IntPtr hwnd, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Callback call, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    public static void Request(uint id) {
        EnumWindows(delegate(IntPtr hwnd, IntPtr data) {
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == id) PostMessage(hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }
}
'@
    foreach ($name in 'UniHub.Host','UniHub.SessionAgent') {
        foreach ($app in Get-Process -Name $name -ErrorAction SilentlyContinue) {
            if ($app.HasExited) { continue }
            if (!$app.Path) { throw "Cannot verify process path: $name" }
            if ($app.Path -ne (Join-Path $root "$name.exe")) { continue }
            [UniHubClose]::Request($app.Id)
            if (!$app.WaitForExit(15000)) { throw "Close $name in all sessions before continuing" }
        }
    }
    return
}
if ($SourceDir) {
    if (Test-Path -LiteralPath $root) { throw "Refusing to overwrite an existing installation: $root" }
    & (Join-Path $PSScriptRoot 'build-installer.ps1') -ValidateOnly $SourceDir
    if (!$PSCmdlet.ShouldProcess($root, 'Deploy validated package to Program Files')) { return }
    New-Item -ItemType Directory -Path $root -ErrorAction Stop | Out-Null
    Assert-ProtectedDeployment (Get-Item -LiteralPath $root -Force)
    Get-ChildItem -LiteralPath $SourceDir -Force | Copy-Item -Destination $root -Recurse
}
Assert-ProtectedDeployment (Get-Item -LiteralPath $root -Force)
foreach ($name in 'UniHub.Daemon.exe','UniHub.Host.exe','LibreHardwareMonitorLib.dll') {
    if (!(Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) { throw "Missing $name" }
}
if ((Get-FileHash -LiteralPath (Join-Path $root 'LibreHardwareMonitorLib.dll')).Hash -ne
    '984B539048880D37257A5EDEAB36378152C54943069F400D68A34565292D35DA') { throw 'Unexpected LHM binary' }

if ((Get-FileHash -LiteralPath (Join-Path $root 'SmbusPIIX4.bin')).Hash -ne
    '91F9B4B1C39E3D399CE48477A89D8F6BD3E58A2241064A4DAEC3A1513DFF56E5') { throw 'Unexpected SmbusPIIX4 module' }

# The administrator's manual portable deployment has no setup actions.
if ($VerifySetup -or (Test-Path -LiteralPath (Join-Path $root 'install-daemon.ps1')) -or
    (Get-ChildItem -LiteralPath $root -Force -Filter 'UniHub.SetupHelper*')) {
    $manifest = Join-Path $root 'UniHub.SetupHelper.sha256'
    if ($VerifySetup -and (Get-FileHash -LiteralPath $manifest).Hash -ne $VerifySetup) { throw 'Invalid setup manifest digest' }
    $files = 'UniHub.SetupHelper.exe','UniHub.SetupHelper.dll','UniHub.SetupHelper.runtimeconfig.json',
        'UniHub.SetupHelper.deps.json','install-daemon.ps1','uninstall-daemon.ps1'
    $lines = @(Get-Content -LiteralPath $manifest -Encoding Ascii)
    if ($lines.Count -ne $files.Count) { throw 'Invalid setup manifest' }
    foreach ($name in $files) {
        $file = Join-Path $root $name
        if (!(Get-Item -LiteralPath $file).Length -or "$((Get-FileHash -LiteralPath $file).Hash)  $name" -cnotin $lines) {
            throw "Changed setup dependency: $name"
        }
    }
}
if ($VerifySetup) { return }

# A staged upgrade may retain the original, stopped service registration.
$existing = Get-CimInstance Win32_Service -Filter "Name='UniHubDaemon'"
if ($existing) {
    if ($existing.State -notin 'Stopped','Running','Start Pending' -or $existing.StartMode -ne 'Auto' -or
        $existing.StartName -ne 'LocalSystem' -or $existing.PathName -ne ('"{0}"' -f $exe)) {
        throw 'Existing service does not match the protected Axis deployment.'
    }
    Write-Output 'Validated existing registration.'
} elseif ($PSCmdlet.ShouldProcess($exe, 'Register Axis service (LocalSystem, automatic start)')) {
    # Preserve literal quotes around the executable in ImagePath on Windows PowerShell and pwsh.
    $info = [Diagnostics.ProcessStartInfo]::new($sc, ('create UniHubDaemon binPath= "\"{0}\"" start= auto obj= LocalSystem' -f $exe))
    $info.UseShellExecute = $false
    $process = [Diagnostics.Process]::Start($info)
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) { throw "sc.exe create failed ($($process.ExitCode))" }
    Write-Output 'Registered. Start with Start-Service UniHubDaemon.'
}
if ($StartAfterInstall -and $PSCmdlet.ShouldProcess($exe, 'Start Axis service')) {
    try {
        if ((Get-Service UniHubDaemon -ErrorAction Stop).Status -eq 'Stopped') {
            Start-Service UniHubDaemon -ErrorAction Stop
        }
        (Get-Service UniHubDaemon).WaitForStatus('Running', [TimeSpan]::FromSeconds(30))
    } catch {
        if (!$existing) { & (Join-Path $PSScriptRoot 'uninstall-daemon.ps1') }
        throw
    }
}
