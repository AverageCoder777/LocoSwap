param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$project = Join-Path $root "LocoSwap\LocoSwap.csproj"

dotnet publish $project -c $Configuration -r $Runtime --self-contained true --nologo
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$output = Join-Path $root "LocoSwap\bin\$Configuration\net11.0-windows\$Runtime\publish"
Write-Host "Published successfully to: $output"
