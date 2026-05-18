param(
  [string]$TrayExe = ".\windows\publish\tray\PicoFan.Tray.exe",
  [string]$ConfigPath = "C:\ProgramData\PicoFan\config.toml",
  [string]$ValueName = "PicoFanTray"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$trayExeFull = Resolve-Path -LiteralPath (Join-Path $root $TrayExe)
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$command = "`"$trayExeFull`" --config `"$ConfigPath`""

New-Item -Path $runKey -Force | Out-Null
Set-ItemProperty -Path $runKey -Name $ValueName -Value $command
Write-Host "Installed tray autostart for current user."
Write-Host $command
