using System.Collections.Generic;

namespace IPbind.Wpf.Services
{
    public enum HelpBlockKind
    {
        CalloutHeading,
        Paragraph,
        Diagram,
        Caption,
        Legend,
        SectionHeading,
        Italic
    }

    public sealed class HelpBlock
    {
        public HelpBlockKind Kind;
        public string Text;
        public bool PageBreakBefore;
    }

    /// <summary>
    /// Single source of Help topic prose. The Help view and the PDF export both
    /// read these blocks, so the exported PDF cannot drift from the on-screen topic.
    /// </summary>
    public static class HelpContent
    {
        static HelpBlock B(HelpBlockKind kind, string text)
        {
            return new HelpBlock { Kind = kind, Text = text };
        }

        public static IList<HelpBlock> WhatBlocks()
        {
            return new List<HelpBlock>
            {
                B(HelpBlockKind.CalloutHeading, "The addresses in the list are given to YOUR laptop, not to the equipment."),
                B(HelpBlockKind.Paragraph, "Your equipment is at 192.168.1.10. The list entry 192.168.1.98/24 gives YOUR laptop the address 192.168.1.98, so it’s in the same range and can talk to 192.168.1.10. The .98 is your laptop’s address, not the equipment’s."),
                B(HelpBlockKind.Paragraph, "Several entries exist because different equipment lives in different ranges, so the laptop gets one address in each range at the same time."),
                B(HelpBlockKind.Diagram, ""),
                B(HelpBlockKind.Caption, "Each line gives your laptop an address in that equipment’s range."),
                B(HelpBlockKind.Legend, "Your laptop’s address"),
                B(HelpBlockKind.Legend, "Equipment address"),
                new HelpBlock { Kind = HelpBlockKind.SectionHeading, Text = "Same street, same range", PageBreakBefore = true },
                B(HelpBlockKind.Paragraph, "Think of each subnet as a street. Devices can only talk directly to neighbors on the same street. Equipment often lives on streets your laptop isn’t on, so IPbind gives your laptop a house on each of those streets: the addresses in the list. Return to DHCP gives those houses back and moves the laptop home to its usual neighborhood, where it’s handed an address automatically."),
                B(HelpBlockKind.SectionHeading, "What DHCP is"),
                B(HelpBlockKind.Paragraph, "On most networks, like at the office or at home, you never have to set your computer’s IP address by hand. A DHCP server, usually built into the router or firewall, takes care of it. When your laptop connects, it calls out to the whole network: “I’m new here, can someone give me an address?” The DHCP server answers with an offer: an address, the way out to the internet (the gateway), and the DNS servers that turn names like google.com into addresses. Your laptop accepts, the server confirms, and you’re connected, usually within a second or two. The address is only on loan, and the laptop quietly renews it while it stays connected."),
                B(HelpBlockKind.Paragraph, "Equipment networks usually have no DHCP server, so when your laptop calls out, nobody answers. Windows then gives itself a placeholder 169.254.x.x address that can’t reach anything. That’s the gap IPbind fills."),
                B(HelpBlockKind.SectionHeading, "What Apply Static IPs does"),
                B(HelpBlockKind.Paragraph, "Apply Static IPs adds every address in the ‘IP addresses to bind’ list to the network adapter you selected, using Windows’ built-in netsh tool. With Keep DHCP on (the default on Windows 10 version 1703 and later), those addresses sit alongside any address DHCP already gave the adapter. With Keep DHCP off, the listed addresses replace it. IPbind doesn’t add a gateway, so these addresses only reach equipment in their own ranges, and your laptop’s regular internet connection, like Wi-Fi, keeps working as usual."),
                B(HelpBlockKind.SectionHeading, "What Return to DHCP does"),
                B(HelpBlockKind.Paragraph, "The addresses you apply stay on the adapter until you click Return to DHCP, even after you close IPbind or restart. Return to DHCP removes exactly the addresses IPbind added, undoes any DNS change it made, and switches the adapter back to automatic (DHCP), so the next network you plug into can hand it a normal address. Click it before you plug into a live network (office, home or public), so your laptop doesn’t carry equipment addresses onto it."),
                B(HelpBlockKind.SectionHeading, "Advanced: Gateway support (optional)"),
                B(HelpBlockKind.Italic, "Most people never need this. If you’re just reaching equipment, you can skip this section."),
                B(HelpBlockKind.Paragraph, "Gateway support lets you point one of your addresses at a router, for setups where a router shares the wire with the equipment but doesn’t hand out addresses. For example, a site might have a cellular router or firewall with its DHCP server turned off, sitting on the same network as the equipment but in a different address range. Add an address in the router’s range, set the gateway to the router, choose which address it’s attached to, and enter DNS servers in Settings. You can then reach the internet through that router and the equipment at the same time."),
                B(HelpBlockKind.Paragraph, "The gateway is added with a very high route metric (9999), so it never takes over from a normal internet connection like Wi-Fi. DNS servers you enter apply to the whole adapter, replacing the ones DHCP provided, until you click Return to DHCP."),
                B(HelpBlockKind.SectionHeading, "What IPbind does not do"),
                B(HelpBlockKind.Paragraph, "IPbind never uploads your address list or adapter choices. Its only internet traffic is the update check, which asks for the latest version number. It doesn’t install a background service.")
            };
        }

        public const string CidrHeadingMeaning = "What CIDR notation means";
        public const string CidrPara1 = "CIDR (Classless Inter-Domain Routing) writes an IPv4 address followed by a slash and a prefix length from /0 to /32, such as 192.168.1.98/24.";
        public const string CidrPara2 = "The number after the slash tells Windows how many leading bits of the 32-bit address identify the network. The remaining bits identify individual devices on that subnet. For /24, the first 24 bits (three octets, mask 255.255.255.0) are fixed, giving 256 addresses from 192.168.1.0 through 192.168.1.255.";
        public const string CidrHeadingGateway = "Gateway and DNS support";
        public const string CidrGateway1 = "By default IPbind doesn’t add a gateway, so the added addresses only reach equipment in their own ranges, and the laptop’s regular internet connection, like Wi-Fi, keeps working as usual. With Gateway support on, the gateway is added with a high route metric of 9999 and “Attach to address” chooses which bound address it is attached to.";
        public const string CidrGateway2 = "DNS is adapter-wide: DNS servers entered in Settings apply to the whole selected adapter, including in Keep DHCP mode, and replace the DNS servers DHCP provided until Return to DHCP. “Attach to address” applies only to the gateway.";
        public const string CidrHeadingPrivate = "Private & Localhost Ranges";
        public const string CidrHeadingBinary = "Last-Octet Binary Reference (/24 to /32)";
        public const string CidrHeadingChart = "IPv4 Subnet Mask Chart (/0 to /32)";
    }
}
