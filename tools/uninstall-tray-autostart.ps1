param(
  [string]$ValueName = "PicoFanTray"
)

$ErrorActionPreference = "Stop"

$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
if (Get-ItemProperty -Path $runKey -Name $ValueName -ErrorAction SilentlyContinue) {
  Remove-ItemProperty -Path $runKey -Name $ValueName
  Write-Host "Removed tray autostart for current user."
} else {
  Write-Host "Tray autostart entry was not present."
}
