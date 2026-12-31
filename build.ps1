param(
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$version = if (Test-Path "$PSScriptRoot\VERSION") { (Get-Content "$PSScriptRoot\VERSION" -Raw).Trim() } else { "0.1.0" }

Write-Host "Building FootballEngine $version ($Configuration)..."
dotnet build "$PSScriptRoot\FootballEngine.slnx" -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Build complete."
