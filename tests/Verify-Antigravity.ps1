[CmdletBinding()]
param([Parameter(Mandatory)][string]$PetPath)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$testRoot = Join-Path $root ('work\antigravity-test-' + [guid]::NewGuid().ToString('N'))
$cfgDir = Join-Path $testRoot 'config'
$bridgeDir = Join-Path $testRoot 'events'
[void][IO.Directory]::CreateDirectory($cfgDir)
[void][IO.Directory]::CreateDirectory($bridgeDir)

$script = Join-Path $root 'Connect-Antigravity.ps1'

function Assert($Cond, [string]$Msg) {
    if (-not $Cond) { throw "FAIL: $Msg" }
    Write-Output "PASS $Msg"
}

try {
    # Pre-seed an unrelated MCP server & hook to verify preservation
    $seedMcp = '{"mcpServers":{"other":{"command":"echo"}}}'
    $seedHooks = '{"other-hook":{"Stop":[]},"clawdpet-lifecycle":{"Stop":[{"type":"command","command":"old"}]}}'
    [IO.File]::WriteAllText((Join-Path $cfgDir 'mcp_config.json'), $seedMcp, (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $cfgDir 'hooks.json'), $seedHooks, (New-Object Text.UTF8Encoding($false)))

    # 1. Install (smoothly upgrades existing clawdpet-lifecycle)
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script -ConfigDirectory $cfgDir -PetPath $PetPath | Out-Null
    $mcp = Get-Content -LiteralPath (Join-Path $cfgDir 'mcp_config.json') -Raw | ConvertFrom-Json
    $hooks = Get-Content -LiteralPath (Join-Path $cfgDir 'hooks.json') -Raw | ConvertFrom-Json
    Assert ($null -ne $mcp.mcpServers.other -and $mcp.mcpServers.clawdpet.command -eq $PetPath) 'MCP merged and preserved other servers'
    Assert ($null -ne $hooks.'other-hook' -and $hooks.'clawdpet-lifecycle'.PreInvocation.Count -eq 1 -and $hooks.'clawdpet-lifecycle'.PreToolUse.Count -eq 1) 'Hooks upgraded cleanly and preserved other hooks'

    # 2. Idempotency (no new backup created)
    $baksBefore = @(Get-ChildItem -LiteralPath $cfgDir -Filter '*.bak').Count
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script -ConfigDirectory $cfgDir -PetPath $PetPath | Out-Null
    $baksAfter = @(Get-ChildItem -LiteralPath $cfgDir -Filter '*.bak').Count
    Assert ($baksAfter -eq $baksBefore) 'Install is idempotent'

    # 3. Real native hook invocation: must always output "{}" and strip prompts
    $env:CLAWD_NO_AUTO_START = '1'
    $env:CLAWD_BRIDGE_DIR = $bridgeDir
    foreach ($ev in @('PreInvocation', 'PreToolUse', 'PostToolUse', 'Stop')) {
        $payload = '{"conversationId":"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee","tool_name":"edit_file","prompt":"DO_NOT_STORE","fullyIdle":true,"terminationReason":"model_stop"}'
        $info = New-Object Diagnostics.ProcessStartInfo
        $info.FileName = $PetPath
        $info.Arguments = '--antigravity-hook ' + $ev
        $info.UseShellExecute = $false
        $info.CreateNoWindow = $true
        $info.RedirectStandardInput = $true
        $info.RedirectStandardOutput = $true
        $info.RedirectStandardError = $true
        $info.EnvironmentVariables['CLAWD_NO_AUTO_START'] = '1'
        $info.EnvironmentVariables['CLAWD_BRIDGE_DIR'] = $bridgeDir
        $p = [Diagnostics.Process]::Start($info)
        $w = New-Object IO.StreamWriter($p.StandardInput.BaseStream, (New-Object Text.UTF8Encoding($false)))
        $w.Write($payload)
        $w.Close()
        $out = $p.StandardOutput.ReadToEnd().Trim()
        $err = $p.StandardError.ReadToEnd().Trim()
        [void]$p.WaitForExit(5000)
        Assert ($p.ExitCode -eq 0 -and $out -eq '{}' -and $err -eq '') "Native hook $ev outputs {} cleanly"
    }
    $events = @(Get-ChildItem -LiteralPath $bridgeDir -Filter 'event-*.json')
    Assert ($events.Count -eq 4) 'All 4 Antigravity events queued'
    foreach ($f in $events) {
        $txt = Get-Content -LiteralPath $f.FullName -Raw -Encoding UTF8
        Assert (-not $txt.Contains('DO_NOT_STORE')) "Event $($f.Name) strips prompt content"
    }

    # 4. Scoped removal
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $script -ConfigDirectory $cfgDir -Remove | Out-Null
    $mcp2 = Get-Content -LiteralPath (Join-Path $cfgDir 'mcp_config.json') -Raw | ConvertFrom-Json
    $hooks2 = Get-Content -LiteralPath (Join-Path $cfgDir 'hooks.json') -Raw | ConvertFrom-Json
    Assert ($null -ne $mcp2.mcpServers.other -and $null -eq $mcp2.mcpServers.PSObject.Properties['clawdpet']) 'Scoped MCP removal preserves other entries'
    Assert ($null -ne $hooks2.'other-hook' -and $null -eq $hooks2.PSObject.Properties['clawdpet-lifecycle']) 'Scoped hook removal preserves other entries'
}
finally {
    Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
}
