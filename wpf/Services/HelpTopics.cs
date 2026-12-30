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
        public const string CidrTopicId = "cidr";

        public static IList<HelpTopic> CreateAll()
        {
            return new List<HelpTopic>
            {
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
                new double[] { 110, 90, 155, 161 },
                false);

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
                new double[] { 70, 90, 130, 110, 116 },
                true);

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
            pdf.AddTable(
                new string[] { "Prefix", "Subnet Mask", "Number of Addresses", "Wildcard" },
                cidrRows,
                new double[] { 70, 148, 150, 148 },
                true);

            return pdf.BuildBytes();
        }
    }
}
