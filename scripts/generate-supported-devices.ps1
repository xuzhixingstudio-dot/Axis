#requires -Version 7.4
<#
.SYNOPSIS
Rebuild the Axis (执一) matrix in docs/SUPPORTED_DEVICES.md, or fail CI with -Check if the tracked copy is stale.
#>
[CmdletBinding()]
param([switch]$Check)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'docs/SUPPORTED_DEVICES.md'
function Read-Data([string]$file) {
    Get-Content -LiteralPath $file -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable -Depth 32
}
function Cell([string]$text) {
    [Net.WebUtility]::HtmlEncode(($text -replace '[\r\n]+',' ')).Replace('|','&#124;').Replace('[','&#91;').Replace(']','&#93;')
}
function Link-Source($file, $label, $parent) {
    "[$(Cell $label)](../$parent/$([Uri]::EscapeDataString($file.Name)))"
}

$catalog = (Read-Data "$root/protocols/firmware/catalog.json").entries
$packs = @(Get-ChildItem -LiteralPath "$root/protocols/packs" -File -Filter '*.json' | Sort-Object Name -Culture en-US)
$manifests = @(Get-ChildItem -LiteralPath "$root/src/adapters" -Directory | Sort-Object Name -Culture en-US |
    ForEach-Object { Get-ChildItem -LiteralPath $_.FullName -Filter 'manifest.json' -File })
if (!$packs.Count -or !$catalog.Count) { throw 'Missing pack or firmware catalog data.' }

function Support-Link($entry, [string]$label) {
    $uri = [Uri]$entry.url
    if (!$uri.IsAbsoluteUri -or $uri.Scheme -ne 'https' -or $uri.UserInfo -or $entry.url -match '[\s()<>|]') {
        throw "Invalid support URL for $($entry.id)"
    }
    "[$(Cell $label)]($($entry.url))"
}

function Find-Support($rule) {
    foreach ($entry in $catalog) {
        $m = $entry.match
        if ($m.vid) {
            if ($rule.vid -ne $m.vid -or ($m.pid -and $rule.pid -notin $m.pid)) { continue }
        } elseif ($m.edid) {
            if ($rule.displayEdid -ne $m.edid) { continue }
        } else {
            $prefix = @($m.prefix | Where-Object {
                $_ -and ([string]$rule.model).StartsWith($_, [StringComparison]::OrdinalIgnoreCase)
            })
            if (!$prefix.Count -and !($rule.protocolFamily -eq 'via-raw' -and 'VIA' -in $m.prefix)) { continue }
        }
        return Support-Link $entry $entry.id
    }
    return '—'
}

function Fingerprint($rule) {
    $parts = @(
        if ($rule.vid) { "$($rule.vid):$($rule.pid ?? '****')" }
        if ($rule.displayEdid) { "EDID $($rule.displayEdid)" }
        if ($rule.chipId) { "Chip $($rule.chipId)" + $(if ($rule.chipMask) { "/$($rule.chipMask)" }) }
        if ($null -ne $rule.interface) { 'MI_{0:D2}' -f $rule.interface }
        if ($rule.usagePage) { "UP $($rule.usagePage)" + $(if ($rule.usage) { "/$($rule.usage)" }) }
        if ($rule.reportLength) { "$($rule.reportLength) B" }
        if ($null -ne $rule.reportId) { "ID $($rule.reportId)" }
    )
    if (!$parts.Count) { return '—' }
    return '<code>' + (Cell ($parts -join ' / ')) + '</code>'
}

$labels = @{
    battery = '电量'; dpi = '灵敏度'; pollingRate = '回报率'; powerManagement = '电源管理'
    lowBattery = '低电量提醒'; receiverIndicators = '接收器指示灯'; rgb = '灯光'
    onboardProfile = '板载配置'; rapidTrigger = '快速触发'; onboardRemap = '板载改键'
    anc = '降噪'; sidetone = '侧音'; audioBalance = '音频平衡'; audioRouting = '音频路由'
    displayDdc = '显示器控制'; telemetry = '传感器'; fanCurve = '风扇曲线'; gpuPowerLimit = '显卡功耗上限'
}
function Capability-List($caps) {
    $items = foreach ($cap in $caps) {
        if ($labels[$cap]) { "$($labels[$cap]) $cap" } else { $cap }
    }
    Cell ($items -join ', ')
}

$tiers = @{ 1 = @(); 2 = @(); 3 = @() }
$byId = @{}
foreach ($file in $packs) {
    $pack = Read-Data $file.FullName
    if (!$pack.id -or !$pack.rules.Count -or $pack.verifiedOnHardware -isnot [bool]) { throw "Invalid pack: $file" }
    foreach ($r in $pack.rules) {
        # Same exact vs. family distinction as DeviceRule.Exact in ProtocolMatcher.
        $exact = $r.pid -or $r.displayEdid -or ($r.chipId -and (!$r.chipMask -or $r.chipMask -eq 'FFFF'))
        $tier = if (!$exact) { 2 } elseif ($pack.verifiedOnHardware) { 1 } else { 3 }
        $family = Link-Source $file $r.protocolFamily 'protocols/packs'
        $caps = @($r.capabilities) + @($r.declarativeControls) | Where-Object { $_ }
        if ($r.pid) { $byId["$($r.vid):$($r.pid)"] += @($caps) }
        $access = switch ($r.permission) {
            'read' { '只读 / Read' }
            'controlled-write' { '受控 / Gated' }
            default { throw "Unknown permission in $file" }
        }
        $model = Cell ($r.model ?? '通用 / Generic')
        $tiers[$tier] += "| $model | $(Fingerprint $r) | $family | $(Capability-List $caps) | $access | $(Find-Support $r) |"
    }
}

$headings = @{
    1 = '实机验证基准 / Hardware-tested baselines'
    2 = '通用协议族 / Protocol families'
    3 = '社区识别包 / Community identification'
}
$lines = @(
    '# Axis (执一) 设备支持矩阵 / Supported devices'
    ''
    '> 由 [生成脚本](../scripts/generate-supported-devices.ps1) 生成。请修改源数据。 / Generated from repository data. Edit the sources.'
    ''
    "**$($packs.Count) 协议包 / packs** · **$(($tiers.Values | ForEach-Object { $_.Count } | Measure-Object -Sum).Sum) 规则 / rules** · **$($manifests.Count) 适配器清单 / manifests** · **$($catalog.Count) 官方入口 / support entries**"
    ''
    'Tier 1 为标有实机证据的包中精确匹配的规则。Tier 2 按族或掩码匹配。Tier 3 为未标实测的精确识别规则。分级只描述[协议包](OPEN_SOURCE_PACK_SPEC.md)，不代表适配器的完整实测范围。'
    ''
    'Tier 1 lists exact rules from packs marked as hardware-tested. Tier 2 uses family or masked matches. Tier 3 lists exact rules without that flag. Pack evidence does not verify every capability or grant write access.'
    ''
    '权限是规则上限。请在官方页面核对具体型号。执一不刷写固件。 / Access is a ceiling. Confirm the model on the vendor site. Axis never flashes firmware.'
    foreach ($tier in 1..3) {
        ''
        "## Tier $tier · $($headings[$tier]) ($($tiers[$tier].Count))"
        ''
        '| 型号 / Model | VID:PID · 识别 / Match | 协议 / Pack | 能力 / Capabilities | 权限 / Access | 官方 / Support |'
        '| --- | --- | --- | --- | --- | --- |'
        $tiers[$tier]
    }
    ''
    '## 适配器清单 / Adapter manifests'
    ''
    '能力优先取清单，缺失时列出同一 VID:PID 的协议包线索。空白项见源文件。 / Capabilities come from manifests or matching pack IDs where noted. See linked sources for details.'
    ''
    '| 适配器 / Adapter | 设备 / Devices | 能力或线索 / Capabilities or hints |'
    '| --- | --- | --- |'
    foreach ($file in $manifests) {
        $m = Read-Data $file.FullName
        $link = Link-Source $file ($m.id -replace '^UniHub\.Adapter\.','') "src/adapters/$([Uri]::EscapeDataString($file.Directory.Name))"
        $ids = @($m.ids) + @($m.devices.usb) + @($m.native.id) | Where-Object { $_ }
        $devices = @(
            if ($m.model -and !$m.ids) { $m.model }
            foreach ($sensor in $m.readOnlySensors) {
                $sensor.model + ' · 只读 / Read' + $(if ($sensor.verifiedOnHardware -eq $false) { ' · 离线 / Offline' })
            }
            foreach ($usb in $m.ids) { "$($m.model) $usb".Trim() }
            foreach ($device in $m.devices) { "$($device.model) $($device.usb)" }
            if ($m.native.id) { "$($m.native.board) $($m.native.id)" }
        )
        $caps = if ($m.capabilities -is [Collections.IDictionary]) { $m.capabilities.Keys }
            else { foreach ($cap in $m.capabilities) { if ($cap -is [string]) { $cap } else { $cap.id } } }
        $hint = if ($caps.Count) { $caps -join ', ' }
        elseif ($m.hardwareReportsEnabled -eq $false) { '离线 / Offline' }
        else {
            $inferred = @($ids | ForEach-Object { $byId[$_] } | Where-Object { $_ } | Sort-Object -Unique -Culture en-US)
            if ($inferred.Count) { "包 / Pack · $($inferred -join ', ')" }
            elseif ($m.format) { $m.format }
            else { '—' }
        }
        if ($m.verifiedOnHardware -eq $false -and $m.access -eq 'Read') {
            $hint += ' · 只读发现 / Read-only discovery · 离线 / Offline'
        }
        $matches = if ($devices.Count) { $devices -join ' · ' } else { $m.category ?? $m.platform ?? '—' }
        "| $link | $(Cell $matches) | $(Cell $hint) |"
    }
    ''
    '## 官方固件与工具 / Official firmware and tools'
    ''
    '| [目录 / Catalog](../protocols/firmware/catalog.json) | 官方入口 / Official support | 类型 / Channel |'
    '| --- | --- | --- |'
    foreach ($entry in $catalog) {
        "| $(Cell $entry.id) | $(Support-Link $entry "$($entry.titleZh) / $($entry.titleEn)") | $(Cell $entry.channelKind) |"
    }
    ''
    '更新 / Regenerate · `pwsh ./scripts/generate-supported-devices.ps1` · CI · `pwsh ./scripts/generate-supported-devices.ps1 -Check`'
)
$content = ($lines -join "`n") + "`n"
if ($Check) {
    if (![IO.File]::Exists($output) -or [IO.File]::ReadAllText($output).ReplaceLineEndings("`n") -cne $content) {
        throw 'SUPPORTED_DEVICES.md is stale. Run pwsh ./scripts/generate-supported-devices.ps1'
    }
} else {
    [IO.File]::WriteAllText($output, $content)
}
Write-Output $output
