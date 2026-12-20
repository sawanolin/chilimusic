using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ChiliMusic;

internal static class LanNetworks
{
    private readonly record struct Link(IPAddress Address, int Prefix, bool Gateway, bool Wireless, bool Virtual);
    private static readonly object Sync = new();
    private static Link[] _links = [];
    private static long _expires;
    private static Link[] Links()
    {
        lock (Sync)
        {
            if (Environment.TickCount64 < _expires) return _links;
            var links = new List<Link>();
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up ||
                        nic.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx)) continue;
                    var properties = nic.GetIPProperties();
                    bool gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
                    var name = nic.Description + " " + nic.Name;
                    bool guest = new[] { "VMware", "VirtualBox", "Hyper-V", "Virtual Ethernet", "TAP-Windows", "Wintun", "Tailscale", "WireGuard" }
                        .Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase));
                    foreach (var a in properties.UnicastAddresses)
                    {
                        var ip = a.Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                        if (!LanHttpServer.IsLocalAddress(ip) && !(Shared(ip) && !guest && gateway && a.PrefixLength >= 16)) continue;
                        links.Add(new(ip, a.PrefixLength, gateway, nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211, guest));
                    }
                }
            }
            catch (NetworkInformationException) { /* A network adapter may be disappearing. */ }
            _links = links.OrderBy(l => l.Virtual).ThenByDescending(l => l.Gateway)
                .ThenBy(l => l.Address.GetAddressBytes()[0] == 169).ThenByDescending(l => l.Wireless).ToArray();
            _expires = Environment.TickCount64 + 4000;
            return _links;
        }
    }
    internal static string[] Addresses() => Links().Select(l => l.Address.ToString()).Distinct().ToArray();

    private static bool Shared(IPAddress ip) => ip.GetAddressBytes() is [100, >= 64 and <= 127, _, _];

    // Carrier-shared addresses alone do not imply LAN membership. Require the
    // same on-link prefix on the actual receiving interface as well.
    internal static bool SameSharedSubnet(IPAddress local, IPAddress peer, int prefix)
    {
        if (!Shared(local) || !Shared(peer) || prefix is < 16 or > 32) return false;
        static uint Bits(IPAddress ip) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
        return ((Bits(local) ^ Bits(peer)) >> (32 - prefix)) == 0;
    }
    internal static bool AcceptPeer(IPAddress local, IPAddress peer) =>
        LanHttpServer.IsLocalAddress(peer) || Shared(peer) && Links().Any(link =>
            link.Address.Equals(local) && SameSharedSubnet(local, peer, link.Prefix));
}
