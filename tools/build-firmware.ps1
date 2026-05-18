param(
  [string]$BuildDir = ".\firmware\pico\build",
  [string]$Board = "pico"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
  cmake -S .\firmware\pico -B $BuildDir -G Ninja -DPICO_BOARD=$Board
  cmake --build $BuildDir --config Release
  Write-Host "UF2: $(Join-Path $BuildDir 'pico-fan.uf2')"
} finally {
  Pop-Location
}
