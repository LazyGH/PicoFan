param(
  [string]$CliExe = ".\windows\publish\cli\PicoFan.Cli.exe",
  [int]$Duty = 40,
  [int]$Seconds = 10,
  [switch]$RunDutyTest
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$cli = Resolve-Path -LiteralPath (Join-Path $root $CliExe)

Write-Host "Querying PicoFan GPU module status..."
& $cli gpu status

if ($RunDutyTest) {
  Write-Host "Running NVAPI duty test at $Duty% for $Seconds seconds. Watch GPU fan RPM/temperature in a separate monitor."
  & $cli gpu test --duty $Duty --seconds $Seconds
  Write-Host "Releasing GPU fan override..."
  & $cli gpu release
} else {
  Write-Host "Status-only check complete. Re-run with -RunDutyTest from an elevated shell to perform a real fan override test."
}
