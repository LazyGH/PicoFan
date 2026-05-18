param(
  [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
  dotnet restore .\windows\PicoFan.sln
  dotnet build .\windows\PicoFan.sln -c $Configuration --no-restore
  dotnet test .\windows\PicoFan.sln -c $Configuration --no-build
  dotnet publish .\windows\PicoFan.Service\PicoFan.Service.csproj -c $Configuration -r win-x64 --self-contained true --no-restore /p:PublishSingleFile=true /p:EnableCompressionInSingleFile=true -o .\windows\publish\service
  dotnet publish .\windows\PicoFan.Cli\PicoFan.Cli.csproj -c $Configuration -r win-x64 --self-contained true --no-restore /p:PublishSingleFile=true -o .\windows\publish\cli
  dotnet publish .\windows\PicoFan.Tray\PicoFan.Tray.csproj -c $Configuration -r win-x64 --self-contained true --no-restore /p:PublishSingleFile=true -o .\windows\publish\tray
} finally {
  Pop-Location
}
