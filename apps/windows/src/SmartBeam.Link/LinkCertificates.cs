using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SmartBeam.Link;

public static class LinkCertificates
{
    public const string FriendlyName = "AutoDCL SmartBeam Pro device link";

    /// <summary>Self-signed ECDSA P-256 server certificate (5 years). Trust comes from the QR fingerprint, not from a CA.</summary>
    public static X509Certificate2 CreateSelfSigned(string subjectName = "SmartBeam Desktop")
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var req = new CertificateRequest($"CN={subjectName}, O=AutoDCL", key, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        req.CertificateExtensions.Add(san.Build());
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(5));
        // Re-import so SChannel can use the private key.
        return X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>Loads the persistent link certificate from CurrentUser\My, creating it once.</summary>
    public static X509Certificate2 GetOrCreatePersistent()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var existing = store.Certificates.Cast<X509Certificate2>()
            .Where(c => c.FriendlyName == FriendlyName && c.HasPrivateKey && c.NotAfter > DateTime.Now.AddDays(30))
            .OrderByDescending(c => c.NotAfter).FirstOrDefault();
        if (existing is not null) return existing;
        using var tmp = CreateSelfSigned();
        var persisted = X509CertificateLoader.LoadPkcs12(tmp.Export(X509ContentType.Pkcs12), null,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);
        if (OperatingSystem.IsWindows()) persisted.FriendlyName = FriendlyName;
        store.Add(persisted);
        return persisted;
    }

    public static string Fingerprint(X509Certificate2 cert) => Convert.ToHexString(SHA256.HashData(cert.RawData)).ToLowerInvariant();

    /// <summary>
    /// Private IPv4 addresses of active, non-loopback interfaces (candidates for the QR code), best first.
    /// The phone must reach the first entry over the workshop network, so real Wi-Fi/Ethernet adapters with a
    /// default gateway come before virtual switches (Hyper-V, WSL, Docker), VPNs and adapters without a gateway.
    /// </summary>
    public static IReadOnlyList<string> LocalIPv4Addresses()
    {
        var candidates = new List<AddressCandidate>();
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            IPInterfaceProperties props;
            try { props = n.GetIPProperties(); } catch (NetworkInformationException) { continue; }
            bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            foreach (var a in props.UnicastAddresses)
                if (a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address))
                    candidates.Add(new AddressCandidate(a.Address.ToString(), n.Name, n.Description, n.NetworkInterfaceType, gateway));
        }
        return SelectAddresses(candidates);
    }

    /// <summary>
    /// Ranked addresses to offer for pairing. Virtual switches (Hyper-V, WSL, Docker) and VPN adapters are left out
    /// whenever a real adapter exists: a phone on the workshop Wi-Fi can never reach them, and offering them led to
    /// pairing codes for an unreachable address. They are still offered when nothing else exists; any address can be typed.
    /// </summary>
    public static IReadOnlyList<string> SelectAddresses(IEnumerable<AddressCandidate> candidates)
    {
        var all = candidates.ToList();
        var real = all.Where(c => !IsVirtual(c)).ToList();
        return RankAddresses(real.Count > 0 ? real : all);
    }

    /// <summary>One IPv4 address on one adapter, as seen when choosing the pairing address.</summary>
    public sealed record AddressCandidate(string Address, string InterfaceName, string Description, NetworkInterfaceType Type, bool HasDefaultGateway);

    private static readonly string[] VirtualMarkers =
        ["vEthernet", "Hyper-V", "Default Switch", "WSL", "VirtualBox", "VMware", "Docker", "Virtual", "Loopback",
         "TAP-", "Tailscale", "ZeroTier", "WireGuard", "OpenVPN", "VPN", "Npcap", "Bluetooth"];

    /// <summary>Orders candidates best first; distinct addresses only. Pure, so it can be unit-tested.</summary>
    public static IReadOnlyList<string> RankAddresses(IEnumerable<AddressCandidate> candidates) =>
        candidates
            .Select((c, i) => (c, i, score: Score(c)))
            .OrderByDescending(x => x.score).ThenBy(x => x.i)
            .Select(x => x.c.Address).Distinct().ToList();

    private static bool IsVirtual(AddressCandidate c) =>
        VirtualMarkers.Any(m => c.InterfaceName.Contains(m, StringComparison.OrdinalIgnoreCase)
                             || c.Description.Contains(m, StringComparison.OrdinalIgnoreCase))
        || c.Type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp;

    private static int Score(AddressCandidate c)
    {
        bool isVirtual = IsVirtual(c);
        bool physical = c.Type is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx;
        int s = 0;
        if (c.HasDefaultGateway) s += 4;
        if (physical) s += 2;
        if (c.Type == NetworkInterfaceType.Wireless80211) s += 1; // phones join Wi-Fi; prefer it when both are equal
        if (isVirtual) s -= 8;
        return s;
    }

    private static bool IsPrivate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168);
    }
}
