<#
.SYNOPSIS
  Builds the AirPrint Link MSI from the published output. Run scripts\publish.ps1 first.
  Requires WiX v5:
    dotnet tool install --global wix --version 5.0.2
    wix extension add -g WixToolset.Firewall.wixext/5.0.2
#>
param(
    [string]$Dist = "$PSScriptRoot\..\dist",
    [string]$Wxs  = "$PSScriptRoot\..\installer\AirPrintLink.wxs",
    [string]$Version  # defaults to <Version> from Directory.Build.props (single source of truth)
)
$ErrorActionPreference = 'Stop'
$env:Path += ";$env:USERPROFILE\.dotnet\tools"

if (-not $Version) {
    $props = [xml](Get-Content "$PSScriptRoot\..\Directory.Build.props")
    $Version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $Version) { throw "Could not read <Version> from Directory.Build.props" }
}

if (-not (Get-Command wix -ErrorAction SilentlyContinue)) {
    throw "WiX not found. Install: dotnet tool install --global wix --version 5.0.2; then add extensions: wix extension add -g WixToolset.Firewall.wixext/5.0.2; wix extension add -g WixToolset.UI.wixext/5.0.2; wix extension add -g WixToolset.Util.wixext/5.0.2"
}
if (-not (Test-Path "$Dist\Service\AirPrintLink.Service.exe")) {
    throw "Publish output not found at $Dist. Run scripts\publish.ps1 first."
}

$distPath = (Resolve-Path $Dist).Path
$out = Join-Path $distPath "AirPrinterLink-$Version.msi"
wix build $Wxs -d "DistDir=$distPath" -d "ProductVersion=$Version" `
    -ext WixToolset.Firewall.wixext -ext WixToolset.UI.wixext -ext WixToolset.Util.wixext -o $out
Write-Host "MSI: $out" -ForegroundColor Green
