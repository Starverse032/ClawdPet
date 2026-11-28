[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Hook')]
    [ValidateSet('PreInvocation', 'PostToolUse', 'Stop')]
    [string]$Event,
    [Parameter(ParameterSetName = 'Install')]
    [string]$ConfigDirectory = (Join-Path $env:USERPROFILE '.gemini\config')
)

$ErrorActionPreference = 'Stop'
if ($PSCmdlet.ParameterSetName -eq 'Install') {
    $petPath = Join-Path $PSScriptRoot 'ClawdPet.exe'
    if (-not (Test-Path -LiteralPath $petPath -PathType Leaf)) {
        throw 'Place this script next to ClawdPet.exe before installing.'
    }
    $hooks = [ordered]@{}
    foreach ($name in @('PreInvocation', 'PostToolUse', 'Stop')) {
        $handler = [ordered]@{
            type = 'command'
            command = 'powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $PSCommandPath + '" -Event ' + $name
            timeout = 3
        }
        if ($name -eq 'PostToolUse') {
            $hooks[$name] = @([ordered]@{ matcher = '*'; hooks = @($handler) })
        } else {
            $hooks[$name] = @($handler)
        }
    }
    $files = @(
        @{ Name = 'mcp_config.json'; Key = 'clawdpet'; Value = [ordered]@{ command = $petPath; args = @('--desktop-mcp') } },
        @{ Name = 'hooks.json'; Key = 'clawdpet-lifecycle'; Value = $hooks }
    )
    foreach ($file in $files) {
        $file.Path = Join-Path $ConfigDirectory $file.Name
        $file.Exists = [IO.File]::Exists($file.Path)
        $file.Before = if ($file.Exists) { [IO.File]::ReadAllText($file.Path) } else { '' }
        $config = if ([string]::IsNullOrWhiteSpace($file.Before)) { [pscustomobject]@{} } else { ConvertFrom-Json -InputObject $file.Before }
        if ($config -isnot [pscustomobject]) { throw "Invalid JSON object in $($file.Path)" }
        $parent = $config
        if ($file.Name -eq 'mcp_config.json') {
            if (-not $config.PSObject.Properties['mcpServers']) {
                $config | Add-Member -NotePropertyName mcpServers -NotePropertyValue ([pscustomobject]@{})
            }
            $parent = $config.mcpServers
            if ($parent -isnot [pscustomobject]) { throw "Invalid mcpServers in $($file.Path)" }
        }
        $existing = $parent.PSObject.Properties[$file.Key]
        if ($existing) {
            if (($existing.Value | ConvertTo-Json -Depth 20 -Compress) -ceq ($file.Value | ConvertTo-Json -Depth 20 -Compress)) { continue }
            throw "A different $($file.Key) entry exists in $($file.Path). Remove or rename it before installing."
        }
        $parent | Add-Member -NotePropertyName $file.Key -NotePropertyValue $file.Value
        $file.After = ($config | ConvertTo-Json -Depth 100) + [Environment]::NewLine
    }
    [void][IO.Directory]::CreateDirectory($ConfigDirectory)
    foreach ($file in $files) {
        if (-not $file.After) { continue }
        $temp = $file.Path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
        try {
            [IO.File]::WriteAllText($temp, $file.After, [Text.UTF8Encoding]::new($false))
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
    Write-Output 'ClawdPet configured. Fully quit and reopen Antigravity, then start a new conversation.'
    return
}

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

    # Reuse the release's desktop action queue with a separate session per conversation.
    # The hook input can contain private content. Only the fields below leave the adapter.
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
    [IO.File]::WriteAllText($stem + '.tmp', (ConvertTo-Json -InputObject $packet -Compress), [Text.UTF8Encoding]::new($false))
    [IO.File]::Move($stem + '.tmp', $stem + '.json')
} catch {
    # Status display failures have no effect on the agent.
} finally {
    [Console]::Out.WriteLine('{}')
}
