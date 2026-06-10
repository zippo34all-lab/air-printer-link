<#
.SYNOPSIS
  Publishes AirPrint Link (service + app) as self-contained win-x64 folders into .\dist.
  No .NET runtime required on the target machine (only the Edge WebView2 runtime, which the
  installer can bootstrap).
#>
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$Dist = "$PSScriptRoot\..\dist"
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."

# Stamp the build string (yyyy.MM.dd, -N for repeat same-day builds) before publishing.
& "$PSScriptRoot\Set-BuildInfo.ps1"

if (Test-Path $Dist) { Remove-Item $Dist -Recurse -Force }

Write-Host "Publishing service..." -ForegroundColor Cyan
dotnet publish "$root\src\AirPrintLink.Service\AirPrintLink.Service.csproj" `
    -c $Configuration -r $Runtime --self-contained true -p:PublishSingleFile=false `
    -o "$Dist\Service"

Write-Host "Publishing app..." -ForegroundColor Cyan
dotnet publish "$root\src\AirPrintLink.App\AirPrintLink.App.csproj" `
    -c $Configuration -r $Runtime --self-contained true -p:PublishSingleFile=false `
    -o "$Dist\App"

Write-Host "Published to $Dist" -ForegroundColor Green
