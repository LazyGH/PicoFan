param(
  [string]$ServiceName = "PicoFanService",
  [string]$ConfigPath = "C:\ProgramData\PicoFan\config.toml",
  [string]$LogPath = "C:\ProgramData\PicoFan\logs",
  [string]$OutputDir = ".\diagnostics"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root $OutputDir
New-Item -ItemType Directory -Force -Path $out | Out-Null

Get-Service -Name $ServiceName -ErrorAction SilentlyContinue | Format-List * | Out-File (Join-Path $out "service.txt")
Get-EventLog -LogName Application -Source $ServiceName -Newest 100 -ErrorAction SilentlyContinue | Format-List * | Out-File (Join-Path $out "eventlog.txt")
dotnet --info | Out-File (Join-Path $out "dotnet-info.txt")
Get-ComputerInfo | Select-Object WindowsProductName, WindowsVersion, OsBuildNumber | Format-List | Out-File (Join-Path $out "windows.txt")
& (Join-Path $root "tools\record-known-good-versions.ps1") -ConfigPath $ConfigPath -OutputPath (Join-Path $OutputDir "known-good-versions.md") | Out-Null

if (Test-Path -LiteralPath $ConfigPath) {
  Copy-Item -LiteralPath $ConfigPath -Destination (Join-Path $out "config.toml")
}
if (Test-Path -LiteralPath $LogPath) {
  Get-ChildItem -LiteralPath $LogPath -Filter "*.jsonl" | Sort-Object LastWriteTime -Descending | Select-Object -First 3 | Copy-Item -Destination $out
}

$cli = Join-Path $root "windows\publish\cli\PicoFan.Cli.exe"
if (Test-Path -LiteralPath $cli) {
  & $cli status > (Join-Path $out "cli-status.txt") 2>&1
}

$zip = "$out.zip"
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
Compress-Archive -Path (Join-Path $out "*") -DestinationPath $zip
Write-Host "Diagnostics: $zip"
