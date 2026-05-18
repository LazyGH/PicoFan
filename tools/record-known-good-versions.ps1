param(
  [string]$ConfigPath = "C:\ProgramData\PicoFan\config.toml",
  [string]$FirmwareUf2 = ".\firmware\pico\build\pico-fan.uf2",
  [string]$LibreHardwareMonitorDir = ".\LibreHardwareMonitor.NET.10",
  [string]$OutputPath = ".\diagnostics\known-good-versions.md"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
if ([System.IO.Path]::IsPathFullyQualified($OutputPath)) {
  $outPath = $OutputPath
} else {
  $outPath = Join-Path $root $OutputPath
}
$outDir = Split-Path -Parent $outPath
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function Resolve-RepoPath([string]$Path) {
  if ([System.IO.Path]::IsPathFullyQualified($Path)) {
    return $Path
  }
  return Join-Path $root $Path
}

function File-Hash-OrMissing([string]$Path) {
  if (Test-Path -LiteralPath $Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
  }
  return "missing"
}

function File-Version-OrMissing([string]$Path) {
  if (Test-Path -LiteralPath $Path) {
    $item = Get-Item -LiteralPath $Path
    $version = $item.VersionInfo.FileVersion
    if ($version) { return $version }
    return "present-no-file-version"
  }
  return "missing"
}

function Git-Rev-OrMissing([string]$Path) {
  if (Test-Path -LiteralPath (Join-Path $Path ".git")) {
    try {
      return (& git -C $Path rev-parse HEAD 2>$null)
    } catch {
      return "git-unavailable"
    }
  }
  return "not-a-git-repo"
}

function Get-Crc32Hex([string]$Text) {
  $table = New-Object 'uint32[]' 256
  for ($i = 0; $i -lt 256; $i++) {
    [uint32]$crc = [uint32]$i
    for ($j = 0; $j -lt 8; $j++) {
      if (($crc -band 1) -ne 0) {
        $crc = [uint32]((0xEDB88320) -bxor ($crc -shr 1))
      } else {
        $crc = [uint32]($crc -shr 1)
      }
    }
    $table[$i] = $crc
  }

  [uint32]$current = 0xFFFFFFFF
  foreach ($b in [System.Text.Encoding]::UTF8.GetBytes($Text)) {
    $index = ($current -bxor $b) -band 0xFF
    $current = [uint32]($table[$index] -bxor ($current -shr 8))
  }

  return ("{0:X8}" -f ([uint32](-bnot $current)))
}

try {
  $windows = Get-ComputerInfo | Select-Object WindowsProductName, WindowsVersion, OsBuildNumber, OsHardwareAbstractionLayer
} catch {
  $windows = [pscustomobject]@{
    WindowsProductName = "unavailable: $($_.Exception.Message)"
    WindowsVersion = "unavailable"
    OsBuildNumber = "unavailable"
    OsHardwareAbstractionLayer = "unavailable"
  }
}

try {
  $gpuControllers = @(Get-CimInstance Win32_VideoController -ErrorAction Stop | Select-Object Name, DriverVersion, DriverDate, PNPDeviceID)
} catch {
  $gpuControllers = @([pscustomobject]@{
    Name = "unavailable: $($_.Exception.Message)"
    DriverVersion = "unavailable"
    DriverDate = "unavailable"
    PNPDeviceID = "unavailable"
  })
}
$dotnetVersion = (& dotnet --version)
$dotnetSdks = (& dotnet --list-sdks)
$dotnetRuntimes = (& dotnet --list-runtimes)

$configFull = Resolve-RepoPath $ConfigPath
$firmwareFull = Resolve-RepoPath $FirmwareUf2
$lhmDirFull = Resolve-RepoPath $LibreHardwareMonitorDir
$lhmLib = Join-Path $lhmDirFull "LibreHardwareMonitorLib.dll"
$lhmExe = Join-Path $lhmDirFull "LibreHardwareMonitor.exe"
$systemPorts = Join-Path $lhmDirFull "runtimes\win\lib\net10.0\System.IO.Ports.dll"

$configId = "missing"
if (Test-Path -LiteralPath $configFull) {
  try {
    $text = Get-Content -LiteralPath $configFull -Raw
    $configId = "hash-only-$(Get-Crc32Hex $text)"
  } catch {
    $configId = "present-unable-to-compute"
  }
}

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("# PicoFan Known-Good Version Record")
$lines.Add("")
$lines.Add("Generated: $(Get-Date -Format o)")
$lines.Add("")
$lines.Add("## Windows")
$lines.Add("")
$lines.Add("- Product: $($windows.WindowsProductName)")
$lines.Add("- Version: $($windows.WindowsVersion)")
$lines.Add("- OS build: $($windows.OsBuildNumber)")
$lines.Add("- HAL: $($windows.OsHardwareAbstractionLayer)")
$lines.Add("")
$lines.Add("## GPU Driver")
$lines.Add("")
foreach ($gpu in $gpuControllers) {
  $lines.Add("- $($gpu.Name)")
  $lines.Add("  - DriverVersion: $($gpu.DriverVersion)")
  $lines.Add("  - DriverDate: $($gpu.DriverDate)")
  $lines.Add("  - PNPDeviceID: $($gpu.PNPDeviceID)")
}
$lines.Add("")
$lines.Add("## .NET")
$lines.Add("")
$lines.Add("- SDK selected: $dotnetVersion")
$lines.Add("- SDKs:")
foreach ($sdk in $dotnetSdks) { $lines.Add("  - $sdk") }
$lines.Add("- Runtimes:")
foreach ($runtime in $dotnetRuntimes) { $lines.Add("  - $runtime") }
$lines.Add("")
$lines.Add("## LibreHardwareMonitor Bundle")
$lines.Add("")
$lines.Add("- Directory: $lhmDirFull")
$lines.Add("- LibreHardwareMonitorLib.dll version: $(File-Version-OrMissing $lhmLib)")
$lines.Add("- LibreHardwareMonitorLib.dll SHA256: $(File-Hash-OrMissing $lhmLib)")
$lines.Add("- LibreHardwareMonitor.exe version: $(File-Version-OrMissing $lhmExe)")
$lines.Add("- LibreHardwareMonitor.exe SHA256: $(File-Hash-OrMissing $lhmExe)")
$lines.Add("- System.IO.Ports.dll version: $(File-Version-OrMissing $systemPorts)")
$lines.Add("- System.IO.Ports.dll SHA256: $(File-Hash-OrMissing $systemPorts)")
$lines.Add("")
$lines.Add("## Pico Firmware")
$lines.Add("")
$lines.Add("- UF2 path: $firmwareFull")
$lines.Add("- UF2 SHA256: $(File-Hash-OrMissing $firmwareFull)")
$lines.Add("- Firmware source git HEAD: $(Git-Rev-OrMissing $root)")
$lines.Add("")
$lines.Add("## Config")
$lines.Add("")
$lines.Add("- Config path: $configFull")
$lines.Add("- Config SHA256: $(File-Hash-OrMissing $configFull)")
$lines.Add("- Config ID from current file content: $configId")
$lines.Add("")
$lines.Add("## NVAPI")
$lines.Add("")
$lines.Add("- nvapi repo path: $(Join-Path $root "nvapi")")
$lines.Add("- nvapi git HEAD: $(Git-Rev-OrMissing (Join-Path $root "nvapi"))")
$lines.Add("- nvapi64.lib SHA256: $(File-Hash-OrMissing (Join-Path $root "nvapi\amd64\nvapi64.lib"))")
$lines.Add("- nvapi.h SHA256: $(File-Hash-OrMissing (Join-Path $root "nvapi\nvapi.h"))")
$lines.Add("")
$lines.Add("## Notes")
$lines.Add("")
$lines.Add("- Keep this file with the validation result for the same machine/config/firmware.")
$lines.Add("- Re-run this script after Windows updates, NVIDIA driver updates, LHM bundle replacement, firmware rebuild/flash, or config changes.")

Set-Content -LiteralPath $outPath -Value $lines -Encoding UTF8
Write-Host "Known-good version report: $outPath"
