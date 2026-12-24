# Run with powershell.exe or pwsh. All registry operations are shadowed by mocks.
$ErrorActionPreference = 'Stop'
$register = Join-Path $PSScriptRoot '..\..\scripts\register-autostart.ps1'
$unregister = Join-Path $PSScriptRoot '..\..\scripts\unregister-autostart.ps1'
foreach ($scriptPath in $register, $unregister) {
    $errors = $null
    [void][Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$null, [ref]$errors)
    if ($errors) { throw $errors[0] }
}

$root = Join-Path $PSScriptRoot "bin\Script check $([guid]::NewGuid())"
$install = Join-Path $root 'package\files'
$aliasPath = Join-Path $root 'junction'
[void][IO.Directory]::CreateDirectory($install)
$agent = Join-Path $install 'UniHub.SessionAgent.exe'
$hostExe = Join-Path $install 'UniHub.Host.exe'
try {
    [IO.File]::WriteAllText($agent, '')
    [IO.File]::WriteAllText($hostExe, '')
    New-Item -ItemType Junction -Path $aliasPath -Target (Join-Path $root 'package') | Out-Null
    & {
        $values = @{}
        $mock = [pscustomobject]@{ Values = $values }
        $mock | Add-Member ScriptMethod GetValueNames { @($this.Values.Keys) }
        $mock | Add-Member ScriptMethod GetValue { param($name) $this.Values[$name] }
        function Test-Path($LiteralPath) { return $true }
        function Get-Item($LiteralPath) { return $mock }
        function New-Item { throw 'Unexpected key creation' }
        function New-ItemProperty($LiteralPath, $Name, $PropertyType, $Value, [switch]$Force) {
            if ($LiteralPath -ne 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run') { throw 'Unexpected key' }
            $values[$Name] = $Value
        }
        function Remove-ItemProperty($LiteralPath, $Name) { $values.Remove($Name) }

        & $register $install -IncludeHost -WhatIf
        if ($values.Count) { throw 'WhatIf registered values' }
        try {
            & $register (Join-Path $aliasPath 'files') -IncludeHost -WhatIf
            throw 'Accepted a junction above the install directory'
        } catch { if ($_.Exception.Message -notlike 'Reparse point*') { throw } }

        & $register $install
        if ($values.Count -ne 1 -or $values.UniHubSessionAgent -ne ('"{0}"' -f $agent)) { throw 'Agent' }
        $values.UniHub = '"{0}"' -f $hostExe
        & $register $install -IncludeHost
        if ($values.Count -ne 2 -or $values.UniHubHost -ne ('"{0}" --minimized' -f $hostExe)) { throw 'Host' }
        & $unregister -WhatIf
        if ($values.Count -ne 2) { throw 'WhatIf removed values' }
        & $unregister -AgentOnly
        if ($values.Count -ne 1 -or !$values.UniHubHost) { throw 'AgentOnly' }
        $values.UniHub = 'unrelated'
        & $unregister
        if ($values.Count -ne 1 -or $values.UniHub -ne 'unrelated') { throw 'Unexpected removal' }
        $values.UniHub = '"{0}"' -f $hostExe
        & $unregister
        if ($values.Count) { throw 'Legacy host registration remains' }
    }
    'Autostart tests passed.'
} finally {
    if ([IO.Directory]::Exists($aliasPath)) { [IO.Directory]::Delete($aliasPath) }
    [IO.File]::Delete($agent)
    [IO.File]::Delete($hostExe)
    [IO.Directory]::Delete($install)
    [IO.Directory]::Delete((Join-Path $root 'package'))
    [IO.Directory]::Delete($root)
}
