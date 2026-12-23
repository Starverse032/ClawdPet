[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\ClawdPet'),
    [switch]$ConnectAntigravity,
    [switch]$DesktopShortcut,
    [switch]$AutoStart,
    [switch]$NoLaunch,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$InstallDir = [IO.Path]::GetFullPath($InstallDir)
$startMenuDir = [Environment]::GetFolderPath('Programs')
$startShortcut = Join-Path $startMenuDir 'ClawdPet.lnk'
$desktopShortcutPath = Join-Path ([Environment]::GetFolderPath('Desktop')) 'ClawdPet.lnk'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Stop-RunningClawd {
    $procs = @(Get-Process -Name 'ClawdPet' -ErrorAction SilentlyContinue)
    if ($procs.Count -eq 0) { return }
    foreach ($p in $procs) {
        try {
            [void]$p.CloseMainWindow()
        } catch { }
    }
    Start-Sleep -Milliseconds 400
    foreach ($p in $procs) {
        try {
            if (-not $p.HasExited) { $p.Kill(); [void]$p.WaitForExit(3000) }
        } catch { }
    }
    Start-Sleep -Milliseconds 300
}

function New-Shortcut([string]$LinkPath, [string]$TargetPath, [string]$IconPath, [string]$WorkDir, [string]$Description) {
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($LinkPath)
    $lnk.TargetPath = $TargetPath
    $lnk.WorkingDirectory = $WorkDir
    if ($IconPath -and (Test-Path -LiteralPath $IconPath)) { $lnk.IconLocation = $IconPath }
    $lnk.Description = $Description
    $lnk.Save()
}

if ($Uninstall) {
    Stop-RunningClawd
    $connectAg = Join-Path $InstallDir 'Connect-Antigravity.ps1'
    if (Test-Path -LiteralPath $connectAg) {
        try { & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $connectAg -Remove } catch { }
    }
    if (Test-Path -LiteralPath $startShortcut) { Remove-Item -LiteralPath $startShortcut -Force }
    if (Test-Path -LiteralPath $desktopShortcutPath) { Remove-Item -LiteralPath $desktopShortcutPath -Force }
    Remove-ItemProperty -Path $runKey -Name 'ClawdPet' -ErrorAction SilentlyContinue
    if (Test-Path -LiteralPath $InstallDir) {
        Remove-Item -LiteralPath $InstallDir -Recurse -Force
    }
    Write-Output "Uninstalled ClawdPet from: $InstallDir"
    return
}

$sourceDir = $PSScriptRoot
$srcExe = Join-Path $sourceDir 'ClawdPet.exe'
if (-not (Test-Path -LiteralPath $srcExe -PathType Leaf)) {
    throw "ClawdPet.exe not found in $sourceDir. Run build.bat first."
}

Stop-RunningClawd
[void][IO.Directory]::CreateDirectory($InstallDir)

$filesToCopy = @(
    'ClawdPet.exe',
    'clawd.ico',
    'Connect-Antigravity.ps1',
    'Connect-ClaudeCode.ps1',
    'Connect-ClaudeDesktop.ps1',
    'Connect-Codex.ps1',
    'Connect-CodexHooks.ps1',
    'Invoke-CodexHook.ps1',
    'Install-ClawdPet.ps1',
    'README.md'
)
foreach ($name in $filesToCopy) {
    $src = Join-Path $sourceDir $name
    if (Test-Path -LiteralPath $src -PathType Leaf) {
        Copy-Item -LiteralPath $src -Destination (Join-Path $InstallDir $name) -Force
    }
}

$exePath = Join-Path $InstallDir 'ClawdPet.exe'
$iconPath = Join-Path $InstallDir 'clawd.ico'

New-Shortcut -LinkPath $startShortcut -TargetPath $exePath -IconPath $iconPath -WorkDir $InstallDir -Description 'Clawd 桌宠 v2.0'
Write-Output "Start Menu shortcut: $startShortcut"

if ($DesktopShortcut) {
    New-Shortcut -LinkPath $desktopShortcutPath -TargetPath $exePath -IconPath $iconPath -WorkDir $InstallDir -Description 'Clawd 桌宠 v2.0'
    Write-Output "Desktop shortcut: $desktopShortcutPath"
}

if ($AutoStart) {
    Set-ItemProperty -Path $runKey -Name 'ClawdPet' -Value ('"' + $exePath + '"')
    Write-Output "AutoStart enabled: $exePath"
}

if ($ConnectAntigravity) {
    $connectScript = Join-Path $InstallDir 'Connect-Antigravity.ps1'
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $connectScript -PetPath $exePath
}

Write-Output "Installed ClawdPet v2.0 to: $InstallDir"

if (-not $NoLaunch) {
    Start-Process -FilePath $exePath -WorkingDirectory $InstallDir
    Write-Output "Launched: $exePath"
}
