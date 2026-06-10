<#
.SYNOPSIS
  Opens Windows Firewall for a development run of the Air Printer Link service
  (inbound TCP <port> for IPP + UDP 5353 for mDNS), so an iPhone can actually connect.
  Run elevated. Remove later with -Remove.
.EXAMPLE
  .\dev-firewall.ps1 -Port 6310
  .\dev-firewall.ps1 -Remove
#>
#Requires -RunAsAdministrator
param(
    [int]$Port = 631,
    [switch]$Remove
)

$ipp  = "Air Printer Link IPP (dev)"
$mdns = "Air Printer Link mDNS (dev)"

netsh advfirewall firewall delete rule name="$ipp"  2>$null | Out-Null
netsh advfirewall firewall delete rule name="$mdns" 2>$null | Out-Null

if ($Remove) {
    Write-Host "Dev firewall rules removed." -ForegroundColor Green
    return
}

netsh advfirewall firewall add rule name="$ipp"  dir=in action=allow protocol=TCP localport=$Port profile=any | Out-Null
netsh advfirewall firewall add rule name="$mdns" dir=in action=allow protocol=UDP localport=5353 profile=any | Out-Null
Write-Host "Firewall opened: TCP $Port (IPP) + UDP 5353 (mDNS), all profiles." -ForegroundColor Green
