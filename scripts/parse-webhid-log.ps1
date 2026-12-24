#requires -Version 7.4
[CmdletBinding()]
param([Parameter(Position=0)][string]$Path, [string]$OutFile, [switch]$Snippet)

$ErrorActionPreference = 'Stop'
if (!$Path -or $Snippet) {
    if (!$Snippet) {
        @'
30 秒采集（PowerShell 7.4+，无需 USBPcap 或重启）
1. 在 Chrome / Edge 打开 https://gearlink.asus.com 或 Razer Synapse Web。
   禁止在升级期间采集。仅连接一台同型号设备，在使用 WebHID 的页面或 iframe 的 F12 Console 中运行下方片段。
2. 在网页进入设置页，等待读取原值。运行 uh.mark()，只操作一项设置一次，等网页回读。
3. 运行 copy(uh.stop()) 解绑并复制。回到 PowerShell 执行
   Get-Clipboard -Raw | Set-Content -Encoding utf8 webhid.json
   pwsh -File scripts/parse-webhid-log.ps1 webhid.json -OutFile diff.json
   记得在原网页恢复设置。脚本不发额外请求，不采集按键。无基线时只列候选，不能据此开写。
   空日志请检查执行上下文，网页若在 Worker 内通信或缓存了方法，页面监听可能看不到它。
'@
    }
    @'
(() => {
  if (window.uh) throw Error("uh already exists");
  const p = HIDDevice.prototype, undo = [], seen = new Set(), rows = [];
  let phase = "before", overflow = false, closed = false;
  function log(d, dir, id, data) {
    if (closed || id !== 0 || !data) return;
    const kb = d.vendorId === 0x0b05 && d.productId === 0x1c7d;
    if (!kb && !(d.vendorId === 0x1532 && d.productId === 0x00e6)) return;
    if (data.byteLength !== (kb ? 64 : 90)) return;
    const a = new Uint8Array(data.buffer ?? data, data.byteOffset ?? 0, data.byteLength);
    if (kb) {
      if (dir === "out" ? a[0] !== 81 || ![44,49,80,87,88,92,98].includes(a[1])
                        : !(a[0] === 37 && [0,1,5,10,14,40].includes(a[1]) || a[0] === 18 && a[1] === 21)) return;
    } else if (![4,7].includes(a[6]) && !(a[6] === 0 && [5,64].includes(a[7]&127))
               || a[6] === 7 && [0,4].includes(a[7]&127)
               || a[5] > 16 && !(a[6] === 4 && (a[7]&127) === 6)
               || a[0] !== (dir === "out" ? 0 : 2) || (a[7] >= 128) !== (dir === "in")) return;
    if (rows.length >= 256) { overflow = true; return; }
    rows.push({phase, device:kb?"0B05:1C7D":"1532:00E6", dir,
      hex:"00"+Array.from(a,x=>x.toString(16).padStart(2,"0")).join("")});
  }
  for (const name of ["sendReport","sendFeatureReport","receiveFeatureReport"]) {
    const original = p[name];
    function observe(...args) {
      try {
        if (name === "sendReport" && this.vendorId === 0x0b05 && this.productId === 0x1c7d && !seen.has(this)) {
          const onInput = e => log(this,"in",e.reportId,e.data);
          this.addEventListener("inputreport",onInput);
          seen.add(this);
          undo.push(()=>this.removeEventListener("inputreport",onInput));
        }
        if (name !== "receiveFeatureReport") log(this,"out",...args);
      } catch {}
      const result = original.apply(this,args);
      if (name === "receiveFeatureReport") result.then(data=>log(this,"in",args[0],data)).catch(()=>{});
      return result;
    }
    p[name] = observe;
    undo.push(()=>{ if (p[name] === observe) p[name] = original; });
  }
  window.uh = {mark:()=>{phase="after"},stop:()=>{
    closed=true; undo.forEach(f=>f()); delete window.uh;
    if (overflow) throw Error("Capture too long; discarded");
    return JSON.stringify(rows);
  }};
})();
'@
    return
}

# Windows offsets include report ID 00. Only compare the explicit parameter region.
# Exclude key events, macros, serial queries, save commands and unrecognised ASUS reports.
$keyboard = @{
    '2505'='5150'; '250A'='5158'; '2500'='515C'; '2501'='5157'
    '250E'='512C'; '2528'='5162'; '1215'='5131'
}
$width = @{'5150'=2; '5158'=2; '515C'=1; '5157'=1; '512C'=14; '5162'=1; '5131'=1}

function Read-Setting($row) {
    if ($row.device -isnot [string] -or $row.phase -isnot [string] -or $row.dir -isnot [string] -or
        $row.phase -cnotin 'before','after' -or $row.dir -cnotin 'in','out' -or
        $row.hex -isnot [string] -or $row.hex -notmatch '\A00(?:[0-9a-f]{128}|[0-9a-f]{180})\z') { return }
    $b = [Convert]::FromHexString($row.hex)
    $incoming = $row.dir -ceq 'in'
    if ($row.device -eq '0B05:1C7D' -and $b.Length -eq 65) {
        if ($b[3] -or $b[4]) { return }
        $code = [Convert]::ToHexString($b,1,2)
        if ($incoming) { $code = $keyboard[$code] }
        if (!$code -or !$width.ContainsKey($code)) { return }
        $start = 5
        $size = $width[$code]
        $device = '0B05:1C7D'
    } elseif ($row.device -eq '1532:00E6' -and $b.Length -eq 91) {
        # Ignore transaction IDs, GET requests, non-success statuses, acknowledgements and battery polls.
        if ($b[3] -or $b[4] -or $b[5] -or $b[90] -or $b[6] -notin 1..80 -or
            ($incoming -and ($b[1] -ne 2 -or $b[8] -lt 128)) -or
            (!$incoming -and ($b[1] -or $b[8] -ge 128))) { return }
        $cmd = $b[8] -band 127
        if (($b[7] -notin 4,7 -and !($b[7] -eq 0 -and $cmd -in 5,64)) -or
            ($b[7] -eq 7 -and $cmd -in 0,4)) { return }
        $code = '{0:X2}{1:X2}' -f $b[7],$cmd
        $start = 9
        $size = [int]$b[6]
        if ($code -eq '0406') {
            # DPI table GET uses fixed padding and one-based indices, SET uses compact zero-based entries.
            if ($b[9] -ne 1 -or $b[11] -notin 1..5 -or $b[10] -notin 1..$b[11]) { return }
            $size = 3 + 7 * $b[11]
            if ($b[6] -ne $(if ($incoming) {80} else {$size})) { return }
            for ($j=0; $j -lt $b[11]; $j++) {
                if ($b[12+7*$j] -ne $j+[int]$incoming) { return }
            }
        } elseif ($size -gt 16) { return }
        $crc = 0
        foreach ($byte in $b[3..88]) { $crc = $crc -bxor $byte }
        if ($crc -ne $b[89]) { return }
        $device = '1532:00E6'
    } else { return }
    $end = if ($b.Length -eq 65) { 64 } else { 88 }
    for ($i=$start+$size; $i -le $end; $i++) { if ($b[$i]) { return } }
    [pscustomobject]@{device=$device; command=$code; start=$start; size=$size; bytes=$b; dir=$row.dir}
}

$file = Get-Item -LiteralPath $Path
if ($file.Length -gt 256KB) { throw '日志过大，已拒绝整批数据。' }
$rows = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json -Depth 6 -NoEnumerate
if ($rows -isnot [array] -or $rows.Count -gt 256) { throw '需要最多 256 条记录的 JSON 数组。' }
$before = @{}
$after = [ordered]@{}
$counts = @{}
foreach ($row in $rows) {
    $frame = Read-Setting $row
    if (!$frame) { continue }
    $key = "$($frame.device)/$($frame.command)/$($frame.size)"
    $counts[$key]++
    if ($row.phase -ceq 'before') { $before[$key] = $frame; continue }
    # Prefer an observed outgoing setting over a subsequent GET: the latter can be stale.
    if ($frame.dir -eq 'out' -or !$after.Contains($key) -or $after[$key].dir -eq 'in') {
        $after[$key] = $frame
    }
}
$changes = @(foreach ($key in $after.Keys) {
    $new = $after[$key]
    $old = $before[$key]
    if ($counts[$key] -gt 32 -or (!$old -and $new.dir -eq 'in')) { continue }
    $diff = @(if ($old) {
        for ($i=$new.start; $i -lt $new.start+$new.size; $i++) {
            if ($new.command -eq '0406' -and $i -ge 12 -and ($i-12)%7 -eq 0) { continue }
            if ($old.bytes[$i] -ne $new.bytes[$i]) {
                [ordered]@{offset=$i; before=$old.bytes[$i].ToString('X2'); after=$new.bytes[$i].ToString('X2')}
            }
        }
    })
    if ($old -and !$diff.Count) { continue }
    [ordered]@{device=$new.device; reportBytes=$new.bytes.Length; command=$new.command; direction=$new.dir
        hasBaseline=[bool]$old; offset=$new.start; parameters=[Convert]::ToHexString($new.bytes,$new.start,$new.size); diff=$diff}
})
$json = [ordered]@{schema='unihub.webhid.diff.v1'; includesReportId=$true; changes=$changes} | ConvertTo-Json -Depth 6
if ($OutFile) { $json | Out-File -LiteralPath $OutFile -Encoding utf8 -NoClobber } else { $json }
