param(
  [string]$ServiceExe = ".\windows\publish\service\PicoFan.Service.exe",
  [string]$ServiceName = "PicoFanService",
  [string]$DisplayName = "Pico Fan Service",
  [string]$ConfigPath = "C:\ProgramData\PicoFan\config.toml",
  [string]$LogPath = "C:\ProgramData\PicoFan\logs",
  [switch]$Start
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
$serviceExeFull = Resolve-Path -LiteralPath (Join-Path $root $ServiceExe)
$configDir = Split-Path -Parent $ConfigPath

New-Item -ItemType Directory -Force -Path $configDir, $LogPath | Out-Null
if (-not (Test-Path -LiteralPath $ConfigPath)) {
  Copy-Item -LiteralPath (Join-Path $root "config\config.example.toml") -Destination $ConfigPath
}

& icacls $configDir /inheritance:e /grant "Administrators:(OI)(CI)F" "SYSTEM:(OI)(CI)F" "Users:(OI)(CI)RX" | Out-Null
& icacls $LogPath /inheritance:e /grant "Administrators:(OI)(CI)F" "SYSTEM:(OI)(CI)F" "Users:(OI)(CI)(RX,WD,AD)" | Out-Null

$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing) {
  throw "Service '$ServiceName' already exists. Run uninstall-service.ps1 first."
}

$binPath = "`"$serviceExeFull`" --config `"$ConfigPath`""
& sc.exe create $ServiceName binPath= $binPath start= auto DisplayName= $DisplayName obj= LocalSystem | Out-Null
& sc.exe failure $ServiceName reset= 86400 actions= restart/5000/restart/10000/restart/30000 | Out-Null
& sc.exe failureflag $ServiceName 1 | Out-Null

if ($Start) {
  Start-Service -Name $ServiceName
}

Write-Host "Installed $ServiceName."
Write-Host "Config: $ConfigPath"
Write-Host "Logs:   $LogPath"
