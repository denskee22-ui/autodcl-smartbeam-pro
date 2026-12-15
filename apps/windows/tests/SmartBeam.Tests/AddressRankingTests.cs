using System.Net.NetworkInformation;
using SmartBeam.Link;
using Xunit;
using C = SmartBeam.Link.LinkCertificates.AddressCandidate;

namespace SmartBeam.Tests;

/// <summary>The pairing QR must default to an address the phone can reach on the workshop network.</summary>
public class AddressRankingTests
{
    [Fact]
    public void RealEthernetBeatsHyperVDefaultSwitchListedFirst()
    {
        // Real case seen in the field: Windows lists the Hyper-V switch first, the QR showed 192.168.176.1 and the phone could not reach it.
        var ranked = LinkCertificates.RankAddresses([
            new C("192.168.176.1", "vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, false),
            new C("192.168.100.28", "Ethernet 2", "Realtek USB GbE Family Controller", NetworkInterfaceType.Ethernet, true),
        ]);
        Assert.Equal(["192.168.100.28", "192.168.176.1"], ranked);
    }

    [Fact]
    public void AdapterWithGatewayBeatsIsolatedAdapter()
    {
        var ranked = LinkCertificates.RankAddresses([
            new C("10.0.0.5", "Ethernet 3", "Intel I219", NetworkInterfaceType.Ethernet, false),
            new C("192.168.1.20", "Wi-Fi", "Intel Wi-Fi 6 AX201", NetworkInterfaceType.Wireless80211, true),
        ]);
        Assert.Equal("192.168.1.20", ranked[0]);
    }

    [Fact]
    public void VirtualAndVpnAdaptersGoLastEvenWithGateway()
    {
        var ranked = LinkCertificates.RankAddresses([
            new C("172.17.0.1", "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter #2", NetworkInterfaceType.Ethernet, true),
            new C("10.8.0.2", "OpenVPN", "TAP-Windows Adapter V9", NetworkInterfaceType.Ethernet, true),
            new C("192.168.0.50", "Wi-Fi", "Qualcomm Wi-Fi", NetworkInterfaceType.Wireless80211, true),
        ]);
        Assert.Equal("192.168.0.50", ranked[0]);
        Assert.Equal(3, ranked.Count); // still offered, so a technician can pick them deliberately
    }

    [Fact]
    public void EqualCandidatesKeepWindowsOrderAndDuplicatesCollapse()
    {
        var ranked = LinkCertificates.RankAddresses([
            new C("192.168.1.10", "Ethernet", "NIC A", NetworkInterfaceType.Ethernet, true),
            new C("192.168.2.10", "Ethernet 2", "NIC B", NetworkInterfaceType.Ethernet, true),
            new C("192.168.1.10", "Ethernet", "NIC A", NetworkInterfaceType.Ethernet, true),
        ]);
        Assert.Equal(["192.168.1.10", "192.168.2.10"], ranked);
    }

    [Fact]
    public void NoCandidatesGivesEmptyList() => Assert.Empty(LinkCertificates.RankAddresses([]));

    [Fact]
    public void OfferedList_HidesVirtualAdaptersWhenARealOneExists()
    {
        // Field case: a pairing code was generated for the Hyper-V switch (192.168.176.1) and the phone could not reach it.
        var offered = LinkCertificates.SelectAddresses([
            new C("192.168.176.1", "vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, false),
            new C("192.168.100.28", "Ethernet 2", "Realtek USB GbE Family Controller", NetworkInterfaceType.Ethernet, true),
        ]);
        Assert.Equal(["192.168.100.28"], offered);
    }

    [Fact]
    public void OfferedList_KeepsVirtualAdaptersWhenNothingElseExists()
    {
        var offered = LinkCertificates.SelectAddresses([
            new C("172.17.0.1", "vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter #2", NetworkInterfaceType.Ethernet, false),
        ]);
        Assert.Equal(["172.17.0.1"], offered);
    }
}
