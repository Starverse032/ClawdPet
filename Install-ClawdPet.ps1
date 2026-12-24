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
        try { [void]$p.CloseMainWindow() } catch { }
    }
    Start-Sleep -Milliseconds 400
    foreach ($p in $procs) {
        try {
            if (-not $p.HasExited) { $p.Kill(); [void]$p.WaitForExit(3000) }
        } catch { }
    }
    Start-Sleep -Milliseconds 300
}

function New-Shortcut([string]$LinkPath, [string]$TargetPath, [string]$WorkDir, [string]$Description) {
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($LinkPath)
    $lnk.TargetPath = $TargetPath
    $lnk.WorkingDirectory = $WorkDir
    $lnk.IconLocation = "$TargetPath,0"
    $lnk.Description = $Description
    $lnk.Save()
}

if ($Uninstall) {
    Stop-RunningClawd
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

$exePath = Join-Path $InstallDir 'ClawdPet.exe'
Copy-Item -LiteralPath $srcExe -Destination $exePath -Force

# Optional README copy if present
$srcReadme = Join-Path $sourceDir 'README.md'
if (Test-Path -LiteralPath $srcReadme -PathType Leaf) {
    Copy-Item -LiteralPath $srcReadme -Destination (Join-Path $InstallDir 'README.md') -Force
}

New-Shortcut -LinkPath $startShortcut -TargetPath $exePath -WorkDir $InstallDir -Description 'Clawd 桌宠 v2.1'
Write-Output "Start Menu shortcut: $startShortcut"

if ($DesktopShortcut) {
    New-Shortcut -LinkPath $desktopShortcutPath -TargetPath $exePath -WorkDir $InstallDir -Description 'Clawd 桌宠 v2.1'
    Write-Output "Desktop shortcut: $desktopShortcutPath"
}

if ($AutoStart) {
    Set-ItemProperty -Path $runKey -Name 'ClawdPet' -Value ('"' + $exePath + '"')
    Write-Output "AutoStart enabled: $exePath"
}

if ($ConnectAntigravity) {
    $connectScript = Join-Path $sourceDir 'Connect-Antigravity.ps1'
    if (Test-Path -LiteralPath $connectScript -PathType Leaf) {
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $connectScript -PetPath $exePath
    }
}

Write-Output "Installed single-file ClawdPet v2.1 to: $InstallDir"

if (-not $NoLaunch) {
    Start-Process -FilePath $exePath -WorkingDirectory $InstallDir
    Write-Output "Launched: $exePath"
}
