<#
.SYNOPSIS
  Tests, publishes, and builds a self-contained Air Printer Link Windows MSI.

.DESCRIPTION
  Run from any PowerShell prompt on Windows. The script installs an isolated, pinned WiX tool and
  required extensions for the current user, runs the Core tests, publishes win-x64 binaries, and
  writes the MSI to .\dist. Administrator rights are not required to build the installer.
#>
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
$wixVersion = '5.0.2'
$wixToolDir = Join-Path $root '.wix-tools'
$wixExe = Join-Path $wixToolDir 'wix.exe'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '.NET 8 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0'
}

Write-Host 'Preparing WiX...' -ForegroundColor Cyan
if (-not (Test-Path $wixExe)) {
    dotnet tool install wix --tool-path $wixToolDir --version $wixVersion
    if ($LASTEXITCODE -ne 0) { throw 'Could not install the private WiX build tool.' }
}
Write-Host "Using isolated WiX $wixVersion" -ForegroundColor DarkGray

foreach ($extension in @(
    "WixToolset.Firewall.wixext/$wixVersion",
    "WixToolset.UI.wixext/$wixVersion",
    "WixToolset.Util.wixext/$wixVersion"
)) {
    & $wixExe extension add -g $extension
    if ($LASTEXITCODE -ne 0) { throw "Could not install WiX extension $extension." }
}

# build-msi.ps1 resolves `wix` normally; put the isolated tool first for this process only.
$env:Path = "$wixToolDir;$env:Path"

Write-Host 'Running tests...' -ForegroundColor Cyan
dotnet test "$root\tests\AirPrintLink.Core.Tests\AirPrintLink.Core.Tests.csproj" `
    -c $Configuration --nologo
if ($LASTEXITCODE -ne 0) { throw 'Tests failed; installer build stopped.' }

Write-Host 'Publishing Windows application and service...' -ForegroundColor Cyan
& "$PSScriptRoot\publish.ps1" -Configuration $Configuration -Runtime $Runtime
if ($LASTEXITCODE -ne 0) { throw 'Windows publish failed; installer build stopped.' }

Write-Host 'Building MSI...' -ForegroundColor Cyan
& "$PSScriptRoot\build-msi.ps1"
if ($LASTEXITCODE -ne 0) { throw 'MSI packaging failed.' }

$msi = Get-ChildItem "$root\dist\AirPrinterLink-*.msi" |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
if (-not $msi) { throw 'The build completed without producing an MSI.' }

Write-Host "Installer ready: $($msi.FullName)" -ForegroundColor Green
