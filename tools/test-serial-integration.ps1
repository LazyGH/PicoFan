param(
  [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
  dotnet test .\windows\PicoFan.Tests\PicoFan.Tests.csproj -c $Configuration --filter FullyQualifiedName~SerialIntegrationTests
} finally {
  Pop-Location
}
