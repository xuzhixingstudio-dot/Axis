function Find-InnoCompiler {
    if ($env:OS -ne 'Windows_NT') { throw 'ISCC requires Windows.' }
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
    throw 'Inno Setup 6.3+ ISCC.exe not found. Install JRSoftware.InnoSetup.'
}

# CI and releases use the identical upstream bytes, including on pre-provisioned runners.
# Inno Setup 6.7.4 ships this translation in the source tree as UTF-8 without BOM.
function Get-VerifiedChineseIsl([string]$Compiler, [string]$DownloadDirectory) {
    $path = Join-Path (Split-Path -Parent $Compiler) 'Languages\ChineseSimplified.isl'
    $expected = '7D544B9BB1D142CFA11F2E5D3CC8ABE2E55F8E066C5124E3772675AA236E1278'
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        $uri = 'https://raw.githubusercontent.com/jrsoftware/issrc/c2913c993858a781fcb455bac8b8949c1c366cb8/Files/Languages/Unofficial/ChineseSimplified.isl'
        $path = Join-Path $DownloadDirectory "ChineseSimplified-$([guid]::NewGuid()).isl"
        Invoke-WebRequest -Uri $uri -OutFile $path -ErrorAction Stop
    }
    $actual = (Get-FileHash -LiteralPath $path -Algorithm SHA256 -ErrorAction Stop).Hash
    if ($actual -ne $expected) { throw "ChineseSimplified.isl SHA-256 mismatch: expected $expected, got $actual" }
    return $path
}
