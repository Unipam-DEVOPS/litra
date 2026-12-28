using System.Net;

namespace Litra.Api;

internal sealed class InternalNetwork
{
    private static readonly IPNetwork[] PrivateRanges =
    [
        IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("127.0.0.1/32")
    ];

    private readonly IPNetwork[] _networks;
    public bool Enabled => _networks.Length != 0;

    public InternalNetwork(IConfiguration config)
    {
        var value = config["InternalHttp:AllowedNetworks"];
        _networks = string.IsNullOrWhiteSpace(value)
            ? [] : value.Split(',', StringSplitOptions.TrimEntries).Select(ParsePrivateRange).ToArray();
        if (Enabled && (!string.IsNullOrWhiteSpace(config["TrustedProxy"]) ||
                        config.GetValue<bool>("FORWARDEDHEADERS_ENABLED")))
            throw new InvalidOperationException("La modalità LAN diretta è incompatibile con gli header del proxy.");
    }

    private static IPNetwork ParsePrivateRange(string text)
    {
        if (!IPNetwork.TryParse(text, out var network) ||
            network.BaseAddress.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            !PrivateRanges.Any(range => range.PrefixLength <= network.PrefixLength && range.Contains(network.BaseAddress)))
            throw new InvalidOperationException("InternalHttp__AllowedNetworks richiede reti IPv4 private in formato CIDR.");
        return network;
    }

    public bool Contains(IPAddress? remote)
    {
        if (remote is null) return false;
        var source = remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote;
        return _networks.Any(network => network.Contains(source));
    }
}
