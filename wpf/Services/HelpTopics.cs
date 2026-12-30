using System;
using System.Collections.Generic;
using System.Globalization;

namespace IPbind.Wpf.Services
{
    public sealed class HelpTopic
    {
        public string Id { get; set; }
        public string NavTitle { get; set; }
        public string Title { get; set; }
        public string Subtitle { get; set; }
        public string SuggestedPdfName { get; set; }
        public Func<byte[]> BuildPdfBytes { get; set; }
    }

    /// <summary>
    /// Central registry of Help topics. Future topics (such as the manual Windows IP guide)
    /// register here and automatically gain topic navigation and offline PDF export.
    /// </summary>
    public static class HelpTopicRegistry
    {
        public const string WhatTopicId = "what";
        public const string CidrTopicId = "cidr";

        public static IList<HelpTopic> CreateAll()
        {
            return new List<HelpTopic>
            {
                new HelpTopic
                {
                    Id = WhatTopicId,
                    NavTitle = "What is this app actually doing?",
                    Title = "What is this app actually doing?",
                    Subtitle = "The addresses in the list are given to your laptop, so it can reach equipment on those networks.",
                    SuggestedPdfName = "IPbind-What-This-App-Does.pdf",
                    BuildPdfBytes = BuildWhatPdfBytes
                },
                new HelpTopic
                {
                    Id = CidrTopicId,
                    NavTitle = "CIDR Notation & Subnets",
                    Title = "CIDR Notation & Subnet Reference",
                    Subtitle = "Plain-English guide to /prefix notation, IPv4 subnet masks, private ranges, and last-octet binary.",
                    SuggestedPdfName = "IPbind-CIDR-Reference.pdf",
                    BuildPdfBytes = BuildCidrPdfBytes
                }
            };
        }


        public static byte[] BuildWhatPdfBytes()
        {
            SimplePdfWriter pdf = new SimplePdfWriter();
            pdf.AddTitle("What is this app actually doing?", "IPbind Help Guide");
            pdf.AddParagraph("The addresses in the list are given to YOUR laptop, not to the equipment.");
            pdf.AddParagraph("Your equipment is at 192.168.1.10. The list entry 192.168.1.98/24 gives YOUR laptop the address 192.168.1.98, so it's in the same range and can talk to 192.168.1.10. The .98 is your laptop's address, not the equipment's.");
            pdf.AddParagraph("Several entries exist because different equipment lives in different ranges, so the laptop gets one address in each range at once.");
            pdf.AddParagraph("Think of each subnet as a street. Devices talk directly only to neighbors on the same street. Equipment often lives on streets your laptop isn't on, so IPbind gives your laptop a house on each of those streets: the addresses in the list. Return to DHCP moves the laptop back to its normal home.");
            pdf.AddHeading("What Apply Static IPs does");
            pdf.AddParagraph("Apply Static IPs adds every address in the list to the network adapter you selected, using Windows netsh. With Keep DHCP on, the default on Windows 10 version 1703 and later, those addresses sit alongside the address DHCP already gave the adapter. With Keep DHCP off, the listed addresses replace the adapter's DHCP address.");
            pdf.AddParagraph("By default IPbind adds no default route, so internet traffic does not head toward the equipment network. If Gateway support is on, the gateway is added with route metric 9999, so it does not beat the laptop's normal internet route. DNS is adapter-wide: DNS servers entered in Settings apply to the whole selected adapter, including in Keep DHCP mode, until Return to DHCP.");
            pdf.AddHeading("What Return to DHCP does");
            pdf.AddParagraph("Return to DHCP removes the addresses IPbind added and puts the adapter back on DHCP, including DNS if IPbind changed it. Those addresses stay on the adapter until then, even after IPbind is closed. Return to DHCP before joining a live network, so the laptop does not carry bench addresses onto that network.");
            pdf.AddHeading("What IPbind does not do");
            pdf.AddParagraph("IPbind does not upload the address list or adapter choices. The only internet traffic is the update check, which asks for the latest version number. IPbind does not install a background service.");
            return pdf.BuildBytes();
        }

        public static byte[] BuildCidrPdfBytes()
        {
            SimplePdfWriter pdf = new SimplePdfWriter();
            pdf.AddTitle(
                "CIDR Notation & IPv4 Subnet Reference",
                "IPbind Help Guide - Offline printable reference");

            pdf.AddHeading("What CIDR notation means");
            pdf.AddParagraph(
                "CIDR (Classless Inter-Domain Routing) writes an IPv4 address followed by a slash and a prefix length from /0 to /32, such as 192.168.1.98/24.");
            pdf.AddParagraph(
                "The number after the slash tells Windows how many leading bits of the 32-bit address identify the network. The remaining bits identify individual devices on that subnet. For example, /24 fixes the first 24 bits (three octets, subnet mask 255.255.255.0), leaving 256 addresses from 192.168.1.0 through 192.168.1.255.");

            pdf.AddHeading("Private & Localhost IPv4 Ranges");
            List<string[]> privRows = new List<string[]>();
            foreach (PrivateRangeRow r in CidrReference.BuildPrivateRanges())
                privRows.Add(new string[] { r.Label, r.Cidr, r.Range, r.Notes });
            pdf.AddTable(
                new string[] { "Type", "CIDR", "Address Range", "Notes" },
                privRows,
                new double[] { 97, 72, 136, 211 },
                new bool[] { false, false, false, false });

            pdf.AddHeading("Last-Octet Binary Reference (/24 to /32)");
            List<string[]> binRows = new List<string[]>();
            foreach (LastOctetBinaryRow r in CidrReference.BuildLastOctetBinaryTable())
            {
                binRows.Add(new string[]
                {
                    r.PrefixText,
                    r.DecimalMask.ToString(CultureInfo.InvariantCulture),
                    r.BinaryMask,
                    r.Addresses.ToString("N0", CultureInfo.InvariantCulture),
                    r.Wildcard.ToString(CultureInfo.InvariantCulture)
                });
            }
            pdf.AddTable(
                new string[] { "Prefix", "Last Octet", "Binary (8 bits)", "Addresses", "Wildcard" },
                binRows,
                new double[] { 60, 90, 126, 120, 120 },
                new bool[] { false, true, false, true, true });

            pdf.AddHeading("Gateway and DNS support");
            pdf.AddParagraph(
                "By default IPbind adds no default route, so the laptop's internet traffic never goes toward the equipment network. With Gateway support on, the gateway is added with a high route metric of 9999 and \"Attach to address\" chooses which bound address it is attached to.");
            pdf.AddParagraph(
                "DNS is adapter-wide: DNS servers entered in Settings apply to the whole selected adapter, including in Keep DHCP mode, and replace the DNS servers DHCP provided until Return to DHCP. \"Attach to address\" applies only to the gateway.");

            pdf.AddHeading("Full IPv4 Subnet Mask Chart (/0 to /32)");
            List<string[]> cidrRows = new List<string[]>();
            foreach (CidrRow r in CidrReference.BuildTable())
            {
                cidrRows.Add(new string[]
                {
                    r.PrefixText,
                    r.SubnetMask,
                    r.AddressCountText,
                    r.WildcardMask
                });
            }
            List<string[]> leftRows = new List<string[]>();
            List<string[]> rightRows = new List<string[]>();
            for (int i = 0; i < cidrRows.Count; i++)
            {
                if (i <= 16) leftRows.Add(cidrRows[i]);
                else rightRows.Add(cidrRows[i]);
            }
            pdf.AddTablePair(
                new string[] { "Prefix", "Subnet Mask", "Addresses", "Wildcard" },
                leftRows,
                rightRows,
                new double[] { 32, 76, 70, 78 },
                new bool[] { false, false, true, true },
                4);

            return pdf.BuildBytes();
        }
    }
}
