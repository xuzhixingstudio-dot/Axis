# No argument checks the source tree. Packaging also verifies exact names and bytes.
param([string]$Directory = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\protocols'
$target = Join-Path $Directory 'protocols'
$packs = @(Get-ChildItem -LiteralPath (Join-Path $source 'packs') -Filter '*.json' -File -Force)
$actual = @(Get-ChildItem -LiteralPath (Join-Path $target 'packs') -Filter '*.json' -File -Force)
if ($packs.Count -lt 8 -or $actual.Count -ne $packs.Count) {
    throw "Missing or changed protocol file count: expected $($packs.Count) (minimum 8), found $($actual.Count)"
}
$schema = Join-Path $source 'schema/device-pack.schema.json'
$files = @('schema/device-pack.schema.json', 'firmware/catalog.json') + @($packs | ForEach-Object { "packs/$($_.Name)" })
$ids = @{}
foreach ($name in $files) {
    $file = Join-Path $target $name
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or !(Get-Item -LiteralPath $file).Length -or
        (Get-FileHash -LiteralPath $file).Hash -ne (Get-FileHash -LiteralPath (Join-Path $source $name)).Hash) {
        throw "Missing or changed protocol file: $name"
    }
    $json = Get-Content -LiteralPath $file -Raw -Encoding UTF8
    $pack = ConvertFrom-Json -InputObject $json
    if ($name -notlike 'packs/*') { continue }
    # PowerShell 7.4+ supports draft 2020-12. Keep the portable gate usable in Windows PowerShell.
    if ($PSVersionTable.PSVersion -ge [version]'7.4' -and !(Test-Json -Json $json -SchemaFile $schema)) {
        throw "Invalid protocol schema: $name"
    }
    if ($pack.version -ne 1 -or $pack.id -cnotmatch '^[a-z0-9][a-z0-9-]{0,63}$' -or $ids.ContainsKey($pack.id) -or
        $pack.license -cne 'MIT' -or $pack.verifiedOnHardware -isnot [bool] -or
        $pack.forbiddenOpcodes -isnot [array] -or $pack.forbiddenOpcodes.Length -ne 6 -or
        $pack.rules -isnot [array] -or !$pack.rules.Length) { throw "Invalid protocol pack: $name" }
    $ids[$pack.id] = $true
    foreach ($opcode in 'firmware','bootloader','flash','ota','bios','vbios') {
        if ($pack.forbiddenOpcodes -cnotcontains $opcode) { throw "Missing prohibition $opcode in $name" }
    }
    foreach ($rule in $pack.rules) {
        if (!$rule.protocolFamily -or $rule.permission -cnotin 'read','controlled-write' -or
            $rule.capabilities -isnot [array] -or !$rule.capabilities.Length) { throw "Invalid rule in $name" }
        if ("$($rule.vid):$($rule.pid)" -in '0451:ACE1','3679:0001','18D1:D002') { throw "Forbidden device in $name" }
    }
}
Write-Output "Protocols OK: $($packs.Count) built-in packs and device-pack.schema.json, firmware/catalog.json"
