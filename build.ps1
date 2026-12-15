param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$dotnet = "X:\build-cache\dotnet-sdk-8\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

$env:NUGET_PACKAGES = "X:\build-cache\nuget"
$env:DOTNET_CLI_HOME = "X:\build-cache\dotnet-home"
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = "1"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

New-Item -ItemType Directory -Force -Path $env:NUGET_PACKAGES, $env:DOTNET_CLI_HOME | Out-Null

$proj = Join-Path $PSScriptRoot "src\ClipMarker\ClipMarker.csproj"
& $dotnet build $proj -c $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Build succeeded: $PSScriptRoot\src\ClipMarker\bin\$Configuration\net8.0-windows\ClipMarker.exe"
