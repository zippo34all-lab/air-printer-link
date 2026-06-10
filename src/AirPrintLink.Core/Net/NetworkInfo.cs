using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace AirPrintLink.Core.Net;

/// <summary>
/// Network interface selection. AirPrint advertising must only expose addresses an iPhone can
/// actually reach: VPN tunnels (tun/tap), VirtualBox/Hyper-V host-only adapters etc. are
/// unreachable from the LAN, and if iOS resolves the printer host to one of those it shows the
/// printer as offline. So everything here filters down to physical Ethernet/Wi-Fi interfaces.
/// </summary>
public static class NetworkInfo
{
    /// <summary>True for a real, up, LAN-facing adapter (Ethernet/Wi-Fi, not virtual/VPN).</summary>
    public static bool IsPhysical(NetworkInterface ni)
    {
        if (ni.OperationalStatus != OperationalStatus.Up)
            return false;
        if (ni.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))
            return false;

        var label = (ni.Name + " " + ni.Description).ToLowerInvariant();
        string[] virtualMarkers =
        {
            "virtual", "vethernet", "vmware", "virtualbox", "hyper-v", "loopback",
            "tun", "tap", "tailscale", "wireguard", "openvpn", "vpn", "docker", "wsl",
        };
        return !virtualMarkers.Any(label.Contains);
    }

    /// <summary>IPv4 addresses of physical LAN interfaces — the set safe to advertise over mDNS.</summary>
    public static IReadOnlyList<IPAddress> LanIPv4Addresses()
    {
        var result = new List<IPAddress>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces().Where(IsPhysical))
            {
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(ua.Address) &&
                        !result.Contains(ua.Address))
                    {
                        result.Add(ua.Address);
                    }
                }
            }
        }
        catch { /* fall through to empty */ }
        return result;
    }

    /// <summary>Primary LAN interface (name + IPv4) for display and adminurl. Prefers physical NICs.</summary>
    public static (string Name, string Ip) Primary()
    {
        try
        {
            var all = NetworkInterface.GetAllNetworkInterfaces();
            // Physical first; fall back to any non-loopback Up interface (e.g. only a VPN exists).
            foreach (var pass in new[] { true, false })
            {
                foreach (var ni in all)
                {
                    if (pass && !IsPhysical(ni)) continue;
                    if (!pass && (ni.OperationalStatus != OperationalStatus.Up ||
                        ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)) continue;

                    var ipv4 = ni.GetIPProperties().UnicastAddresses
                        .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address));
                    if (ipv4 is not null)
                        return (FriendlyType(ni), ipv4.Address.ToString());
                }
            }
        }
        catch { /* fall through */ }
        return ("Network", "127.0.0.1");
    }

    private static string FriendlyType(NetworkInterface ni) => ni.NetworkInterfaceType switch
    {
        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
        NetworkInterfaceType.Ethernet => "Ethernet",
        _ => ni.Name,
    };
}
