param(
  [string]$CliExe = ".\windows\publish\cli\PicoFan.Cli.exe",
  [int]$Duty = 40,
  [int]$Seconds = 10,
  [switch]$RunDutyTest
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$cli = Resolve-Path -LiteralPath (Join-Path $root $CliExe)
$nvmlDll = "C:\Windows\System32\nvml.dll"

Write-Host "NVML DLL: $nvmlDll"
if (Test-Path -LiteralPath $nvmlDll) {
  $dll = Get-Item -LiteralPath $nvmlDll
  Write-Host "NVML DLL version: $($dll.VersionInfo.FileVersion)"
  Write-Host "NVML DLL SHA256: $((Get-FileHash -LiteralPath $nvmlDll -Algorithm SHA256).Hash)"
} else {
  Write-Warning "NVML DLL was not found at $nvmlDll"
}

Write-Host "Querying PicoFan GPU module status..."
& $cli gpu status

if ($RunDutyTest) {
  Write-Host "Running NVML duty test at $Duty% for $Seconds seconds. Watch GPU fan RPM/temperature in a separate monitor."
  Write-Host "This changes NVML fan control to manual during the test and should release it afterward."
  & $cli gpu test --duty $Duty --seconds $Seconds
  Write-Host "Requesting GPU fan release to driver/default control..."
  & $cli gpu release
} else {
  Write-Host "Status-only check complete. Re-run with -RunDutyTest from an elevated shell to perform a real fan override test."
}
