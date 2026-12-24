#Requires -Version 7.4
# Keep Windows CI unfiltered. These cases load the native Host or the x64 Windows-only LHM assembly.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$previous = $env:TMPDIR
Push-Location -LiteralPath $root
try {
    if ($IsMacOS) {
        # The application rejects symlinked parent directories. macOS aliases /var to /private/var.
        $env:TMPDIR = (realpath ([IO.Path]::GetTempPath()))
        if ($LASTEXITCODE) { throw 'Cannot resolve the system temporary folder' }
    }
    $windowsOnly = @(
        '.SwitchPressTests', '.InstallerTests',
        '.PawnSensorTests.PinnedBinaryHasOnlyPawnResourcesAndNoLegacyDriver',
        '.PawnSensorTests.UnsupportedProcessorNeverOpensAmdModule'
    )
    $filter = ($windowsOnly | ForEach-Object { "FullyQualifiedName!~$_" }) -join '&'
    dotnet test UniHub.CrossPlatform.slnf -c Release -m:1 --filter $filter
    if ($LASTEXITCODE) { throw "Cross-platform tests failed ($LASTEXITCODE)" }
} finally {
    Pop-Location
    $env:TMPDIR = $previous
}
