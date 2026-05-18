param(
  [string]$ServiceName = "PicoFanService",
  [string]$CliExe = ".\windows\publish\cli\PicoFan.Cli.exe",
  [int]$RestartWaitSeconds = 15
)

$ErrorActionPreference = "Stop"

function Assert-Admin {
  $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
  $principal = [Security.Principal.WindowsPrincipal]::new($identity)
  if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this script from an elevated PowerShell session."
  }
}

Assert-Admin
$root = Split-Path -Parent $PSScriptRoot
$cli = Resolve-Path -LiteralPath (Join-Path $root $CliExe)

Write-Host "Initial service state:"
Get-Service -Name $ServiceName | Format-List Name,Status,StartType

Write-Host "Querying service status through CLI..."
& $cli status

Write-Host "Restarting $ServiceName..."
Restart-Service -Name $ServiceName -Force
Start-Sleep -Seconds $RestartWaitSeconds

Write-Host "Service state after restart:"
Get-Service -Name $ServiceName | Format-List Name,Status,StartType

Write-Host "Querying status after restart. Verify Pico reconnect/config resend in the JSON:"
& $cli status
