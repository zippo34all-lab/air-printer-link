<#
.SYNOPSIS
  Installs AirPrint Link: copies binaries, registers the Windows service, opens the firewall
  (TCP 631 + UDP 5353), creates a Start Menu shortcut, and launches the tray app.
  Run elevated (right-click > Run as administrator). Run .\publish.ps1 first.
#>
#Requires -RunAsAdministrator
param(
    [string]$Dist = "$PSScriptRoot\..\dist",
    [string]$InstallDir = "$env:ProgramFiles\Air Printer Link",
    [int]$Port = 631
)
$ErrorActionPreference = 'Stop'

if (-not (Test-Path "$Dist\Service\AirPrintLink.Service.exe")) {
    throw "Publish output not found at $Dist. Run .\publish.ps1 first."
}

Write-Host "Copying files to $InstallDir ..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item "$Dist\*" $InstallDir -Recurse -Force

$svcExe = Join-Path $InstallDir 'Service\AirPrintLink.Service.exe'
$appExe = Join-Path $InstallDir 'App\AirPrintLink.exe'

Write-Host "Registering Windows service..." -ForegroundColor Cyan
sc.exe stop  AirPrintLink 2>$null | Out-Null
sc.exe delete AirPrintLink 2>$null | Out-Null
sc.exe create AirPrintLink binPath= "`"$svcExe`"" start= auto DisplayName= "Air Printer Link" | Out-Null
sc.exe description AirPrintLink "Shares local printers to iPhone/iPad via AirPrint (IPP + Bonjour/mDNS)." | Out-Null
sc.exe start  AirPrintLink | Out-Null

Write-Host "Configuring Windows Firewall..." -ForegroundColor Cyan
netsh advfirewall firewall delete rule name="Air Printer Link IPP"  2>$null | Out-Null
netsh advfirewall firewall add rule name="Air Printer Link IPP"  dir=in action=allow protocol=TCP localport=$Port profile=any | Out-Null
netsh advfirewall firewall delete rule name="Air Printer Link mDNS" 2>$null | Out-Null
netsh advfirewall firewall add rule name="Air Printer Link mDNS" dir=in action=allow protocol=UDP localport=5353 profile=any | Out-Null

Write-Host "Creating Start Menu shortcut..." -ForegroundColor Cyan
$lnk = Join-Path ([Environment]::GetFolderPath('CommonStartMenu')) 'Programs\Air Printer Link.lnk'
$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut($lnk)
$sc.TargetPath = $appExe
$sc.WorkingDirectory = (Split-Path $appExe)
$sc.Save()

Start-Process $appExe
Write-Host "Done. Service is running and the app has launched (it lives in the tray)." -ForegroundColor Green
Write-Host "Note: install the Edge WebView2 Runtime if the window fails to open." -ForegroundColor Yellow
