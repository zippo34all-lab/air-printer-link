<#
.SYNOPSIS
  Builds a portable self-contained Air Printer Link ZIP.

.DESCRIPTION
  The portable package does not install a Windows service. It contains:
    - Service\AirPrintLink.Service.exe
    - App\AirPrintLink.exe
    - Start-Service.ps1       foreground service host
    - Start-App.ps1           tray/window app
    - Start-Portable.ps1      starts service in a new console and then starts the app
    - README-portable.txt

  The target machine still needs Edge WebView2 Runtime. For network printing, allow TCP 631
  (or the selected port) and UDP 5353 through Windows Firewall.
#>
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$Dist = "$PSScriptRoot\..\dist",
    [int]$Port = 631
)
$ErrorActionPreference = 'Stop'

$root = Resolve-Path "$PSScriptRoot\.."
$distPath = [IO.Path]::GetFullPath($Dist)
$publishDir = Join-Path $distPath 'portable-publish'

& "$PSScriptRoot\publish.ps1" -Configuration $Configuration -Runtime $Runtime -Dist $publishDir

$versionJson = Get-Content (Join-Path $root 'src\AirPrintLink.App\webui\version.json') -Raw | ConvertFrom-Json
$version = $versionJson.version
$build = $versionJson.build
$safeBuild = ($build -replace '[^\w.-]', '-')

$packageName = "AirPrinterLink-portable-$version-$safeBuild-$Runtime"
$packageDir = Join-Path $distPath $packageName
$zipPath = Join-Path $distPath "$packageName.zip"

if (Test-Path $packageDir) { Remove-Item $packageDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
New-Item -ItemType Directory -Force -Path $packageDir | Out-Null

Copy-Item (Join-Path $publishDir 'Service') (Join-Path $packageDir 'Service') -Recurse -Force
Copy-Item (Join-Path $publishDir 'App') (Join-Path $packageDir 'App') -Recurse -Force

@'
param([int]$Port = __PORT__)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$env:AIRPRINTLINK_PORT = [string]$Port
Write-Host "Air Printer Link service is starting on port $Port." -ForegroundColor Cyan
Write-Host "Keep this window open while using the portable build." -ForegroundColor Yellow
& (Join-Path $root 'Service\AirPrintLink.Service.exe')
'@.Replace('__PORT__', [string]$Port) | Set-Content (Join-Path $packageDir 'Start-Service.ps1') -Encoding utf8

@'
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Start-Process -FilePath (Join-Path $root 'App\AirPrintLink.exe') -WorkingDirectory (Join-Path $root 'App')
'@ | Set-Content (Join-Path $packageDir 'Start-App.ps1') -Encoding utf8

@'
param([int]$Port = __PORT__)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$svc = Join-Path $root 'Start-Service.ps1'
$app = Join-Path $root 'Start-App.ps1'
Start-Process powershell.exe -ArgumentList @('-NoExit','-ExecutionPolicy','Bypass','-File',"`"$svc`"","-Port",$Port) -WorkingDirectory $root
Start-Sleep -Seconds 2
& $app
'@.Replace('__PORT__', [string]$Port) | Set-Content (Join-Path $packageDir 'Start-Portable.ps1') -Encoding utf8

@"
Air Printer Link portable
Version: $version
Build: $build
Runtime: $Runtime

How to run:
1. Extract this folder.
2. Open PowerShell in this folder.
3. Run:
   powershell -ExecutionPolicy Bypass -File .\Start-Portable.ps1

The portable package does not install a Windows service. The service runs in a console window;
keep that window open while printing.

Firewall:
- TCP $Port must be allowed for IPP.
- UDP 5353 must be allowed for mDNS/Bonjour discovery.
- If needed, run from an elevated PowerShell:
  netsh advfirewall firewall add rule name="Air Printer Link Portable IPP" dir=in action=allow protocol=TCP localport=$Port profile=any
  netsh advfirewall firewall add rule name="Air Printer Link Portable mDNS" dir=in action=allow protocol=UDP localport=5353 profile=any

Requirements:
- Windows x64.
- Microsoft Edge WebView2 Runtime.

Notes:
- Configuration is still stored in %ProgramData%\AirPrintLink\config.json.
- Printers should be visible to iPhone/iPad/macOS via AirPrint and Android via IPP Everywhere/Mopria.
"@ | Set-Content (Join-Path $packageDir 'README-portable.txt') -Encoding utf8

Compress-Archive -Path (Join-Path $packageDir '*') -DestinationPath $zipPath -Force
Remove-Item $publishDir -Recurse -Force

Write-Host "Portable folder: $packageDir" -ForegroundColor Green
Write-Host "Portable ZIP:    $zipPath" -ForegroundColor Green
