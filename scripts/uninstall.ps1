<#
.SYNOPSIS
  Removes AirPrint Link: stops/deletes the service, removes firewall rules, the shortcut,
  the autostart entry, and the install directory. Run elevated.
#>
#Requires -RunAsAdministrator
param(
    [string]$InstallDir = "$env:ProgramFiles\Air Printer Link"
)

Get-Process AirPrintLink -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

sc.exe stop   AirPrintLink 2>$null | Out-Null
sc.exe delete AirPrintLink 2>$null | Out-Null

foreach ($rule in 'Air Printer Link IPP','Air Printer Link mDNS','Air Printer Link IPP (dev)','Air Printer Link mDNS (dev)','AirPrint Link IPP','AirPrint Link mDNS') {
    netsh advfirewall firewall delete rule name="$rule" 2>$null | Out-Null
}

foreach ($name in 'Air Printer Link.lnk','AirPrint Link.lnk') {
    Remove-Item (Join-Path ([Environment]::GetFolderPath('CommonStartMenu')) "Programs\$name") -ErrorAction SilentlyContinue
}

# Per-user autostart entry (HKCU Run), if present.
try { Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'AirPrintLink' -ErrorAction SilentlyContinue } catch { }

if (Test-Path $InstallDir) { Remove-Item $InstallDir -Recurse -Force -ErrorAction SilentlyContinue }

Write-Host "AirPrint Link uninstalled." -ForegroundColor Green
