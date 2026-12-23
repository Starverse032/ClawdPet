[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(ParameterSetName = 'Install')]
    [switch]$Remove,
    [Parameter(Mandatory, ParameterSetName = 'Hook')]
    [ValidateSet('PreInvocation', 'PreToolUse', 'PostToolUse', 'Stop')]
    [string]$Event,
    [Parameter(ParameterSetName = 'Install')]
    [string]$ConfigDirectory = (Join-Path $env:USERPROFILE '.gemini\config'),
    [Parameter(ParameterSetName = 'Install')]
    [string]$PetPath
)

$ErrorActionPreference = 'Stop'
if ($PSCmdlet.ParameterSetName -eq 'Install') {
    if (-not $PetPath) { $PetPath = Join-Path $PSScriptRoot 'ClawdPet.exe' }
    $PetPath = [IO.Path]::GetFullPath($PetPath)
    if (-not $Remove -and -not (Test-Path -LiteralPath $PetPath -PathType Leaf)) {
        throw "ClawdPet.exe not found: $PetPath"
    }

    $mcpPath = Join-Path $ConfigDirectory 'mcp_config.json'
    $hooksPath = Join-Path $ConfigDirectory 'hooks.json'

    $hookSpec = [ordered]@{}
    foreach ($name in @('PreInvocation', 'PreToolUse', 'PostToolUse', 'Stop')) {
        $handler = [ordered]@{
            type = 'command'
            command = '"' + $PetPath + '" --antigravity-hook ' + $name
            timeout = 3
        }
        if ($name -eq 'PreToolUse' -or $name -eq 'PostToolUse') {
            $hookSpec[$name] = @([ordered]@{ matcher = '*'; hooks = @($handler) })
        } else {
            $hookSpec[$name] = @($handler)
        }
    }

    $files = @(
        @{
            Path = $mcpPath
            ParentKey = 'mcpServers'
            Key = 'clawdpet'
            Value = [ordered]@{ command = $PetPath; args = @('--desktop-mcp') }
        },
        @{
            Path = $hooksPath
            ParentKey = $null
            Key = 'clawdpet-lifecycle'
            Value = $hookSpec
        }
    )

    foreach ($file in $files) {
        $file.Exists = [IO.File]::Exists($file.Path)
        $file.Before = if ($file.Exists) { [IO.File]::ReadAllText($file.Path) } else { '' }
        $file.After = $null
        if (-not $file.Exists -and $Remove) { continue }
        $config = if ([string]::IsNullOrWhiteSpace($file.Before)) { [pscustomobject]@{} } else { ConvertFrom-Json -InputObject $file.Before }
        if ($config -isnot [pscustomobject]) { throw "Invalid JSON object in $($file.Path)" }

        $parent = $config
        if ($file.ParentKey) {
            if (-not $config.PSObject.Properties[$file.ParentKey]) {
                if ($Remove) { continue }
                $config | Add-Member -NotePropertyName $file.ParentKey -NotePropertyValue ([pscustomobject]@{})
            }
            $parent = $config.PSObject.Properties[$file.ParentKey].Value
            if ($parent -isnot [pscustomobject]) { throw "Invalid $($file.ParentKey) in $($file.Path)" }
        }

        $existing = $parent.PSObject.Properties[$file.Key]
        if ($Remove) {
            if (-not $existing) { continue }
            $parent.PSObject.Properties.Remove($file.Key)
            $file.After = ($config | ConvertTo-Json -Depth 100) + [Environment]::NewLine
            continue
        }

        if ($existing) {
            $oldJson = $existing.Value | ConvertTo-Json -Depth 20 -Compress
            $newJson = $file.Value | ConvertTo-Json -Depth 20 -Compress
            if ($oldJson -ceq $newJson) { continue }
            # Smoothly upgrade existing clawdpet entry in place (backup is created below).
            $parent | Add-Member -NotePropertyName $file.Key -NotePropertyValue $file.Value -Force
        } else {
            $parent | Add-Member -NotePropertyName $file.Key -NotePropertyValue $file.Value
        }
        $file.After = ($config | ConvertTo-Json -Depth 100) + [Environment]::NewLine
    }

    $changed = $false
    [void][IO.Directory]::CreateDirectory($ConfigDirectory)
    foreach ($file in $files) {
        if (-not $file.After) { continue }
        $changed = $true
        $temp = $file.Path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
        try {
            [IO.File]::WriteAllText($temp, $file.After, (New-Object Text.UTF8Encoding($false)))
            if ($file.Exists) {
                if ([IO.File]::ReadAllText($file.Path) -cne $file.Before) { throw "Configuration changed: $($file.Path)" }
                $backup = $file.Path + '.clawdpet-' + (Get-Date -Format 'yyyyMMdd-HHmmss-ffff') + '.bak'
                [IO.File]::Replace($temp, $file.Path, $backup)
                Write-Output "Backup: $backup"
            } else {
                [IO.File]::Move($temp, $file.Path)
            }
        } finally {
            if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
        }
    }

    if ($Remove) {
        Write-Output $(if ($changed) { 'Removed ClawdPet Antigravity MCP and lifecycle hooks.' } else { 'No ClawdPet Antigravity configuration to remove.' })
    } else {
        Write-Output $(if ($changed) { 'Connected ClawdPet to Antigravity (MCP + native lifecycle hooks). Fully quit and reopen Antigravity to apply.' } else { 'ClawdPet Antigravity integration already up to date.' })
    }
    return
}

# Legacy PowerShell hook adapter fallback (kept for backwards compatibility with older hooks.json).
try {
    $reader = New-Object IO.StreamReader([Console]::OpenStandardInput(), [Text.Encoding]::UTF8)
    $buffer = New-Object char[] 4096
    $inputJson = New-Object Text.StringBuilder
    while (($count = $reader.Read($buffer, 0, $buffer.Length)) -gt 0) {
        if ($inputJson.Length + $count -gt 2MB) { return }
        [void]$inputJson.Append($buffer, 0, $count)
    }
    $payload = ConvertFrom-Json -InputObject $inputJson.ToString()
    $conversation = [guid]::Empty
    if (-not [guid]::TryParseExact($payload.conversationId, 'D', [ref]$conversation)) { return }

    $action = 'thinking'
    $label = 'Antigravity · 思考中…'
    $duration = 120
    if ($Event -eq 'Stop' -and $payload.fullyIdle -ne $false) {
        $action = 'idle'
        $label = ''
        $duration = 1
        if ($payload.terminationReason -eq 'model_stop' -and -not $payload.error) {
            $action = 'happy'
            $label = 'Antigravity · 回复完成'
            $duration = 6
        }
    }

    $now = [datetime]::UtcNow
    $packet = @{
        Session = 'desktop:antigravity:' + $conversation.ToString('N')
        Event = 'DesktopAction'
        Source = 'desktop'
        Action = $action
        Text = $label
        Duration = $duration
        Ticks = $now.Ticks
        Request = [guid]::NewGuid().ToString('N')
    }
    $dir = Join-Path $env:APPDATA 'ClawdPet\claude-code'
    [void][IO.Directory]::CreateDirectory($dir)
    $stem = Join-Path $dir ('event-' + $now.Ticks.ToString('D19') + '-' + $packet.Request)
    [IO.File]::WriteAllText($stem + '.tmp', (ConvertTo-Json -InputObject $packet -Compress), (New-Object Text.UTF8Encoding($false)))
    [IO.File]::Move($stem + '.tmp', $stem + '.json')
} catch {
    # Status display failures have no effect on the agent.
} finally {
    [Console]::Out.WriteLine('{}')
}
