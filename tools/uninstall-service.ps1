param(
  [string]$ServiceName = "PicoFanService",
  [string]$DataPath = "C:\ProgramData\PicoFan",
  [switch]$PurgeData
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

$service = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($service) {
  try {
    $cli = Join-Path (Split-Path -Parent $PSScriptRoot) "windows\publish\cli\PicoFan.Cli.exe"
    if (Test-Path -LiteralPath $cli) {
      & $cli gpu release | Out-Null
    }
  } catch {
    Write-Warning "GPU release command failed: $_"
  }

  if ($service.Status -ne "Stopped") {
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
  }
  & sc.exe delete $ServiceName | Out-Null
}

if ($PurgeData -and (Test-Path -LiteralPath $DataPath)) {
  Remove-Item -LiteralPath $DataPath -Recurse -Force
} else {
  Write-Host "Preserved data at $DataPath"
}
