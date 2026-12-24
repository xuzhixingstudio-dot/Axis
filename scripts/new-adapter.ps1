#requires -Version 7.4
<#
.SYNOPSIS
Create an offline, read-only adapter and its independent test project.
.EXAMPLE
pwsh ./scripts/new-adapter.ps1 -Id SampleVendorHid -Category Pointer -VendorName "Acme" -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[A-Z][A-Za-z0-9]{0,63}\z', Options='None')][string]$Id,
    [Parameter(Mandatory)][ValidateSet('Pointer','Audio','Display','Gpu','System','Keyboard','Controller','Deck','Session',
        IgnoreCase=$false)][string]$Category,
    [Parameter(Mandatory)][ValidateLength(1,80)][ValidatePattern('\A[\p{L}\p{N}][\p{L}\p{M}\p{N} .&()+_-]*\z')][string]$VendorName
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$name = "UniHub.Adapter.$Id"
$adapter = Join-Path $root "src/adapters/$name"
$tests = Join-Path $root "tests/$name.Tests"

foreach ($parent in @('src','src/adapters','tests')) {
    $item = Get-Item -LiteralPath (Join-Path $root $parent) -Force
    if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a real directory: $parent"
    }
}
foreach ($path in @($adapter, $tests)) {
    $existing = Get-ChildItem -LiteralPath (Split-Path $path) -Force -Name
    if ($existing -contains (Split-Path $path -Leaf)) { throw "Target already exists: $path" }
}
if (!$PSCmdlet.ShouldProcess("$adapter + $tests", 'Create read-only adapter and tests')) { return }

# Reserve both new directories before writing. No -Force, and every file uses CreateNew.
$null = New-Item -ItemType Directory -Path $adapter
$null = New-Item -ItemType Directory -Path $tests
$null = New-Item -ItemType Directory -Path (Join-Path $adapter 'fixtures')
function Write-NewFile([string]$path, [string]$content) {
    $stream = [IO.File]::Open($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $text = if ($path.EndsWith('.json')) { $content } else { $content.Replace('__NAME__', $name).Replace('__CATEGORY__', $Category) }
        $stream.Write([Text.Encoding]::UTF8.GetBytes($text.ReplaceLineEndings("`n").TrimEnd() + "`n"))
    } finally { $stream.Dispose() }
}

Write-NewFile "$adapter/$name.csproj" @'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <ProjectReference Include="../../UniHub.Shared/UniHub.Shared.csproj" />
    <ProjectReference Include="../../UniHub.Transport/UniHub.Transport.csproj" />
    <None Update="manifest.json" CopyToOutputDirectory="PreserveNewest" TargetPath="$(AssemblyName)/manifest.json" />
  </ItemGroup>
</Project>
'@

$manifest = [ordered]@{
    id = $name; version = 1; vendor = $VendorName; category = $Category
    probe = "$name.Probe"; driver = "$name.Driver"
    access = 'Read'; hardwareReportsEnabled = $false; writeLocked = $true
    ids = @(); capabilities = @(); offlineOnly = @('Battery')
    integrity = [ordered]@{ algorithm = 'SHA-256'; source = 'host-signed catalog'; requiredBeforeLoad = $true }
}
Write-NewFile "$adapter/manifest.json" ($manifest | ConvertTo-Json -Depth 5)
Write-NewFile "$adapter/Protocol.md" @'
# __NAME__ · __CATEGORY__

Offline demonstration only. The two synthetic bytes in fixtures/sample.json are
battery percent (0–100) and charging (0 or 1). They are not a hardware protocol.
No device matches, no handles are acquired and no writes are available.

Before enabling hardware, document the public specification, version, license
and independent evidence. Record VID/PID, connection, interface, usage, lengths,
awake vs. receiver-only behavior and anonymized test vectors. Keep the denylist.
Update both Probe and the manifest. Pull current state on startup and reconnect.
Document release, confirmed independent readback, mismatch handling and recovery
before proposing writes. Never add firmware operations or signing material.

Run from the repository root with dotnet test tests/__NAME__.Tests
'@
Write-NewFile "$adapter/Probe.cs" @'
namespace __NAME__;

public static class Probe
{
    // Populate only after verifying the exact collection and connection state.
    private static readonly HashSet<(ushort Vid, ushort Pid)> Supported = [];

    public static bool Matches(ushort vid, ushort pid) =>
        (vid, pid) is not ((0x0451, 0xACE1) or (0x3679, 0x0001) or (0x18D1, 0xD002))
        && Supported.Contains((vid, pid));
}
'@
Write-NewFile "$adapter/Codec.cs" @'
using UniHub.Shared;

namespace __NAME__;

public static class Codec
{
    // Synthetic fixture only. Keep decoding independent of transport and I/O.
    public static Battery Decode(ReadOnlySpan<byte> sample) =>
        sample is [<= 100, <= 1] ? new Battery(sample[0], sample[1] == 1)
            : throw new ArgumentException("Invalid offline sample.", nameof(sample));
}
'@
Write-NewFile "$adapter/Driver.cs" @'
using UniHub.Shared;
using UniHub.Transport;

namespace __NAME__;

public sealed class Driver : IDisposable
{
    public DeviceCategory Category => DeviceCategory.__CATEGORY__;
    public Access Access => Access.Read;
    public Battery? Current { get; private set; }

    public Battery Pull(IReadOnlySource<Battery> source)
    {
        Release();
        return Current = source.Read();
    }

    public void Release() => Current = null;
    public void Dispose() => Release();
}
'@
Write-NewFile "$adapter/fixtures/sample.json" @'
{ "synthetic": true, "bytes": [72, 0] }
'@
Write-NewFile "$tests/$name.Tests.csproj" @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
    <PackageReference Include="xunit" Version="2.9.3" />
    <PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" PrivateAssets="all" />
    <ProjectReference Include="../../src/adapters/__NAME__/__NAME__.csproj" />
    <None Include="../../src/adapters/__NAME__/fixtures/sample.json" Link="sample.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
'@
Write-NewFile "$tests/AdapterTests.cs" @'
using System.Text.Json;
using UniHub.Shared;
using UniHub.Transport;
using Xunit;

namespace __NAME__.Tests;

public sealed class AdapterTests
{
    private sealed class Sample(byte[] bytes) : IReadOnlySource<Battery>
    {
        public Battery Read() => Codec.Decode(bytes);
    }

    [Fact]
    public void PullAndReleaseSyntheticSample()
    {
        using var json = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "sample.json")));
        var bytes = json.RootElement.GetProperty("bytes").EnumerateArray().Select(x => x.GetByte()).ToArray();
        using var driver = new Driver();
        Assert.Equal(DeviceCategory.__CATEGORY__, driver.Category);
        Assert.Equal(Access.Read, driver.Access);
        Assert.Equal(new Battery(72, false), driver.Pull(new Sample(bytes)));
        driver.Release();
        Assert.Null(driver.Current);
    }

    [Fact]
    public void RejectMalformedSamplesAndUnknownDevices()
    {
        Assert.Throws<ArgumentException>(() => Codec.Decode([101, 0]));
        Assert.Throws<ArgumentException>(() => Codec.Decode([72]));
        Assert.False(Probe.Matches(0x0451, 0xACE1));
        Assert.False(Probe.Matches(0x3679, 0x0001));
        Assert.False(Probe.Matches(0x18D1, 0xD002));
        Assert.False(Probe.Matches(0xFFFF, 0xFFFF));
    }
}
'@
Write-Output "Created $name. Run: dotnet test tests/$name.Tests"
