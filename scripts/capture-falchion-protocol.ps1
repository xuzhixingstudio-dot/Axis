#requires -Version 7.4
# Run from the project root. No installation, input logging, raw capture files or HID writes.
[CmdletBinding()]
param([switch]$CheckOnly, [ValidateRange(5,30)][int]$Seconds = 12)

$ErrorActionPreference = 'Stop'
if (-not ('FalchionUsb' -as [type])) {
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
public static class FalchionUsb {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        int disposition, int flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputSize,
        byte[] output, int outputSize, out int returned, IntPtr overlapped);
    static byte[] Query(string path, uint code, byte[] input) {
        using var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        var result = new byte[4096];
        if (h.IsInvalid || !DeviceIoControl(h, code, input, input.Length, result, result.Length, out int n, IntPtr.Zero))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        return result.AsSpan(0, n).ToArray();
    }
    public static string Hub(string filter) =>
        System.Text.Encoding.Unicode.GetString(Query(filter, 0x22200c, Array.Empty<byte>())).TrimEnd('\0');
    public static int Address(string parent, int port) {
        var info = Query(@"\\?\" + parent.Replace('\\','#') + "#{f18a0e88-c30c-11d0-8815-00a0c906bed8}",
            0x220448, BitConverter.GetBytes(port));
        if (info.Length < 35 || BitConverter.ToUInt16(info,12) != 0x0b05 || BitConverter.ToUInt16(info,14) != 0x1c7d ||
            BitConverter.ToUInt32(info,31) != 1) throw new InvalidOperationException("Wrong device");
        return BitConverter.ToUInt16(info,25);
    }

    // Unblock the pipe reader even when the keyboard is idle.
    public static System.Threading.Timer Deadline(System.Diagnostics.Process child, int seconds) =>
        new System.Threading.Timer(_ => {
            try { if (!child.HasExited) child.Kill(); }
            catch (InvalidOperationException) { } // already closed
        }, null, seconds * 1000, System.Threading.Timeout.Infinite);

    // USBPcap link type 249, little endian. Only keep matching settings OUTs.
    public static byte[][] Parse(System.IO.Stream stream, int bus, int address, byte[] commands) {
        using var reader = new System.IO.BinaryReader(stream, System.Text.Encoding.UTF8, true);
        var frames = new System.Collections.Generic.List<byte[]>();
        var endpoints = new System.Collections.Generic.HashSet<byte>();
        bool identified = false;
        int writes = 0;
        var header = reader.ReadBytes(24);
        if (header.Length != 24 || BitConverter.ToUInt32(header,0) != 0xa1b2c3d4 ||
            BitConverter.ToUInt32(header,20) != 249) throw new System.IO.InvalidDataException("Expected USBPcap .pcap");
        while (true) {
            var record = reader.ReadBytes(16);
            if (record.Length == 0) break;
            if (record.Length != 16) throw new System.IO.InvalidDataException("Partial record");
            var size = BitConverter.ToInt32(record,8);
            if (size < 27 || size > 65535 || size != BitConverter.ToInt32(record,12))
                throw new System.IO.InvalidDataException("Truncated or oversized transfer");
            var p = reader.ReadBytes(size);
            if (p.Length != size) throw new System.IO.InvalidDataException("Incomplete transfer");
            if (BitConverter.ToUInt16(p,17) != bus || BitConverter.ToUInt16(p,19) != address) continue;
            int start = BitConverter.ToUInt16(p,0);
            if (start < 27 || start > size || BitConverter.ToUInt32(p,23) != size-start)
                throw new System.IO.InvalidDataException("Bad USB header");
            var data = p.AsSpan(start);
            // USBPcap --inject-descriptors emits synthetic IRP 0 device and configuration descriptors.
            if (p[22] == 2 && start == 28 && p[27] == 3 && p[21] == 0x80 && p[16] == 1 &&
                BitConverter.ToUInt64(p,2) == 0 && data.Length >= 9) {
                if (data[0] == 18 && data[1] == 1 && data.Length == 18) {
                    if (identified || BitConverter.ToUInt16(data[8..]) != 0x0b05 ||
                        BitConverter.ToUInt16(data[10..]) != 0x1c7d)
                        throw new System.IO.InvalidDataException("Device changed");
                    identified = true;
                } else if (identified && data[0] == 9 && data[1] == 2) {
                    bool vendor = false;
                    for (int i=0; i<data.Length;) {
                        int n = data[i];
                        if (n < 2 || i+n > data.Length) throw new System.IO.InvalidDataException("Bad descriptor");
                        if (data[i+1] == 4) vendor = n >= 9 && data[i+2] == 1 && data[i+3] == 0 && data[i+5] == 3;
                        if (vendor && data[i+1] == 5 && n >= 7 && data[i+2] is > 0 and < 16 &&
                            (data[i+3] & 3) == 3) endpoints.Add(data[i+2]);
                        i += n;
                    }
                }
                continue;
            }
            if (!identified || p[16] != 0 || (p[21] & 0x80) != 0 || data.IsEmpty) continue;
            if (p[22] == 2 && start == 28 && p[27] == 0 && p[21] == 0) {
                if (data.Length > 73) throw new System.IO.InvalidDataException("Large control stream");
                if (data.Length < 8 || BitConverter.ToUInt32(data) != 0x02000921 ||
                    BitConverter.ToUInt16(data[4..]) != 1 || BitConverter.ToUInt16(data[6..]) != data.Length-8) continue;
                data = data[8..];
            } else if (p[22] != 1 || !endpoints.Contains(p[21])) {
                if (p[22] == 3) throw new System.IO.InvalidDataException("Bulk stream");
                continue;
            }
            if (++writes > 64 || data.Length > 65) throw new System.IO.InvalidDataException("Excessive traffic");
            // Report ID 0 is implicit on USB, explicit in Windows HID buffers.
            if (data.Length == 65 && data[0] == 0) data = data[1..];
            if (data.Length != 64 || data[0] != 0x51 || Array.IndexOf(commands,data[1]) < 0) continue;
            if (frames.Count >= 16) throw new System.IO.InvalidDataException("Discarding multi-block stream");
            var report = new byte[65];
            data.CopyTo(report.AsSpan(1));
            frames.Add(report);
        }
        if (!identified) throw new System.IO.InvalidDataException("Missing 0B05:1C7D descriptor");
        return frames.ToArray();
    }
}
'@
}

function Parse-FalchionCapture {
    param([Parameter(Mandatory)][IO.Stream]$Stream, [ValidateRange(1,65535)][int]$Bus,
        [ValidateRange(1,127)][int]$Address, [ValidateSet('Actuation','RT','Color')][string]$Step)
    $codes = @{Actuation = @(0x4F,0x50); RT = @(0x54,0x5B); Color = @(0x2C)}
    $frames = [FalchionUsb]::Parse($Stream,$Bus,$Address,$codes[$Step])
    $last = @{}
    foreach ($frame in $frames) {
        $code = $frame[2]
        $first = !$last.ContainsKey($code)
        if ($first) { $last[$code] = [byte[]]::new(65) }
        $changes = @(foreach ($offset in 3..64) {
            if ($last[$code][$offset] -ne $frame[$offset]) {
                [ordered]@{offset=$offset; before=$last[$code][$offset]; after=$frame[$offset]}
            }
        })
        $last[$code] = $frame
        [ordered]@{step=$Step; command=('51 {0:X2}' -f $code); baseline=$(if ($first) {'zero'} else {'previous'}); diff=$changes}
    }
}

function Find-CaptureTool([string]$Name) {
    foreach ($folder in 'USBPcap','Wireshark','Wireshark\extcap') {
        $file = Join-Path $env:ProgramFiles "$folder\$Name.exe"
        if (Test-Path -LiteralPath $file -PathType Leaf) { return $file }
    }
    (Get-Command "$Name.exe" -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
}

function Get-FalchionLocation([string]$Tool) {
    $nodes = @(Get-PnpDevice -PresentOnly -InstanceId 'USB\VID_0B05&PID_1C7D\*')
    if ($nodes.Count -ne 1) { throw '需要唯一在线的 0B05:1C7D。' }
    $props = Get-PnpDeviceProperty -InstanceId $nodes[0].InstanceId -KeyName DEVPKEY_Device_Address,DEVPKEY_Device_Parent
    $parent = ($props | Where-Object KeyName -eq DEVPKEY_Device_Parent).Data
    $port = ($props | Where-Object KeyName -eq DEVPKEY_Device_Address).Data
    $address = [FalchionUsb]::Address($parent, $port)
    $hub = $parent
    while ($hub -like 'USB\VID_*') {
        $hub = (Get-PnpDeviceProperty -InstanceId $hub -KeyName DEVPKEY_Device_Parent).Data
    }
    if ($hub -notlike 'USB\ROOT_HUB*' -or $address -notin 1..127) { throw '无法验证 USB 根集线器或地址。' }
    $filters = @(foreach ($line in (& $Tool --extcap-interfaces)) {
        if ($line -match '^interface \{value=(\\\\\.\\USBPcap(\d+))\}') {
            $path = $Matches[1]
            $bus = [int]$Matches[2]
            if ([FalchionUsb]::Hub($path).Contains($hub.Replace('\','#')+'#', [StringComparison]::OrdinalIgnoreCase)) {
                [pscustomobject]@{Path=$path; Bus=$bus; Address=$address}
            }
        }
    })
    if ($filters.Count -ne 1) { throw '无法唯一匹配 USBPcap 根集线器，已停止。' }
    $filters[0]
}

function Read-FalchionStep($Tool,$Location,$Step) {
    $process = [Diagnostics.Process]::new()
    $process.StartInfo.FileName = $Tool
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.RedirectStandardOutput = $true
    $process.StartInfo.Arguments = "-d $($Location.Path) --devices $($Location.Address) --inject-descriptors -o -"
    try {
        if (!$process.Start()) { throw 'USBPcap 启动失败。' }
        $deadline = [FalchionUsb]::Deadline($process,$Seconds)
        try {
            $pipe = $process.StandardOutput.BaseStream
            $timer = [Diagnostics.Stopwatch]::StartNew()
            Write-Host "正在采集 $Step，请在 $Seconds 秒内完成操作。"
            $rows = @(Parse-FalchionCapture $pipe $Location.Bus $Location.Address $Step)
            if ($timer.Elapsed.TotalSeconds -lt $Seconds-0.2) { throw 'USBPcap 提前退出，整轮弃用。' }
        } finally {
            $deadline.Dispose()
            if (!$process.HasExited) { $process.Kill() }
            $process.WaitForExit()
        }
        $after = Get-FalchionLocation $Tool
        if ($after.Path -ne $Location.Path -or $after.Address -ne $Location.Address) { throw '设备已变更。' }
        $rows
    } finally {
        $process.Dispose()
    }
}

if ($MyInvocation.InvocationName -eq '.') { return }
$tool = Find-CaptureTool USBPcapCMD
Write-Host "Wireshark = $(Find-CaptureTool Wireshark) | tshark = $(Find-CaptureTool tshark) | USBPcapCMD = $tool"
if ($CheckOnly) { return }
if (!$tool) { throw '未安装 USBPcapCMD。请先自行安装 USBPcap 和驱动。Wireshark 和 tshark 可选。' }
if (!([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrator')) {
    throw '请用管理员 PowerShell 7.4+ 运行，脚本不会自行提权。'
}
Write-Host '先打开奥创或 Gear Link 设置页，确认没有固件更新，关闭其他控制软件。全程不要升级、拔插或打字。'
$steps = [ordered]@{Actuation='1/3 只改一次触发点'; RT='2/3 打开再关闭 RT'; Color='3/3 只改一次静态灯色'}
$reports = @(foreach ($step in $steps.Keys) {
    if ((Read-Host "$($steps[$step])。确认无升级后输入 GO，看到采集提示再操作") -cne 'GO') { throw '已取消。' }
    $location = Get-FalchionLocation $tool
    $rows = @(Read-FalchionStep $tool $location $step)
    if (!$rows.Count) { Write-Warning "$step 未发现匹配的设置报文。" }
    $rows
})
if (!$reports.Count) { throw '无符合条件的报文，未写文件。' }
$dir = Join-Path $PSScriptRoot "../exports/$(Get-Date -Format yyyy-MM-dd)-falchion"
[void][IO.Directory]::CreateDirectory($dir)
$file = Join-Path $dir "diff-$([Guid]::NewGuid().ToString('N')).json"
[ordered]@{device='0B05:1C7D'; interface='MI_01'; reportBytes=65; reports=$reports} |
    ConvertTo-Json -Depth 8 | Out-File -LiteralPath $file -Encoding utf8 -NoClobber
Write-Host "已保存 $($reports.Count) 条脱敏差异至 $file"
