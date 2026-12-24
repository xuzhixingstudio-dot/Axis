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
    if ($RunTests) {
        if (!(Get-ChildItem -LiteralPath $env:NUGET_PACKAGES -Directory | Select-Object -First 1)) {
            throw 'Expected restored packages in the checkout'
        }
        Write-Host "Medium IL verified. Temp: $([IO.Path]::GetTempPath()) NuGet: $env:NUGET_PACKAGES"
    }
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

    # Loading a profile alone leaves the runner administrator's temp paths in the child environment.
    $testRoot = (New-Item -ItemType Directory -Path $env:AXIS_TEST_ROOT).FullName
    & icacls.exe $testRoot /grant "*$($user.SID.Value):(OI)(CI)M"
    if ($LASTEXITCODE) { throw 'Cannot grant access to the test profile' }
    $testEnv = @{
        TEMP = Join-Path $testRoot 'temp'
        TMP = Join-Path $testRoot 'temp'
        USERPROFILE = Join-Path $testRoot 'home'
        DOTNET_CLI_HOME = Join-Path $testRoot 'home'
        APPDATA = Join-Path $testRoot 'home/AppData/Roaming'
        LOCALAPPDATA = Join-Path $testRoot 'home/AppData/Local'
        NUGET_PACKAGES = $env:NUGET_PACKAGES
    }
    foreach ($path in $testEnv.TEMP, $testEnv.APPDATA, $testEnv.LOCALAPPDATA) {
        [IO.Directory]::CreateDirectory($path) | Out-Null
    }
    $credential = [PSCredential]::new("$env:COMPUTERNAME\$name", $password)
    $log = Join-Path $root 'temp/standard-user.log'
    $errors = Join-Path $root 'temp/standard-user.err'
    $process = Start-Process -FilePath (Join-Path $PSHOME 'pwsh.exe') -Credential $credential -LoadUserProfile `
        -ArgumentList "-NoProfile -NonInteractive -File `"$PSCommandPath`" -RunTests" `
        -Environment $testEnv -WorkingDirectory $root -RedirectStandardOutput $log -RedirectStandardError $errors -PassThru -Wait
    Get-Content -LiteralPath $log,$errors
    if ($process.ExitCode) { throw "Standard-user tests failed ($($process.ExitCode))" }
} finally {
    Remove-LocalUser -SID $user.SID
}
