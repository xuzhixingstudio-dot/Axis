#Requires -Version 7.4
# Hosted Windows runners start elevated. Use a disposable local account on the CI VM only.
param([switch]$RunTests)
$ErrorActionPreference = 'Stop'
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
if ($RunTests -or !$admin) {
    if ($admin -or !(whoami.exe /groups | Select-String 'S-1-16-8192')) { throw 'Expected a medium-integrity test process' }
    whoami.exe
    dotnet test UniHub.sln -c Release --no-build -m:1
    exit $LASTEXITCODE
}
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Refusing to provision a test account outside a GitHub-hosted runner'
}
$name = 'uh' + [guid]::NewGuid().ToString('N').Substring(0,12)
$password = ConvertTo-SecureString ("Aa1!" + [guid]::NewGuid().ToString('N')) -AsPlainText -Force
$user = New-LocalUser -Name $name -Password $password
try {
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $user
    & icacls.exe $root /grant "*$($user.SID.Value):(OI)(CI)M"
    if ($LASTEXITCODE) { throw 'Cannot grant access to the checkout' }
    $credential = [PSCredential]::new("$env:COMPUTERNAME\$name", $password)
    $log = Join-Path $root 'temp/standard-user.log'
    $errors = Join-Path $root 'temp/standard-user.err'
    $process = Start-Process -FilePath (Join-Path $PSHOME 'pwsh.exe') -Credential $credential -LoadUserProfile `
        -ArgumentList "-NoProfile -NonInteractive -File `"$PSCommandPath`" -RunTests" `
        -WorkingDirectory $root -RedirectStandardOutput $log -RedirectStandardError $errors -PassThru -Wait
    Get-Content -LiteralPath $log,$errors
    if ($process.ExitCode) { throw "Standard-user tests failed ($($process.ExitCode))" }
} finally {
    Remove-LocalUser -SID $user.SID
}
