using System;
using System.Collections.Generic;
using System.Globalization;

namespace IPbind.Wpf.Services
{
    public sealed class CidrRow
    {
        public int Prefix { get; set; }
        public string PrefixText { get { return "/" + Prefix; } }
        public string SubnetMask { get; set; }
        public ulong AddressCount { get; set; }
        public string AddressCountText { get { return AddressCount.ToString("N0", CultureInfo.InvariantCulture); } }
        public string WildcardMask { get; set; }
    }

    public sealed class PrivateRangeRow
    {
        public string Label { get; set; }
        public string Cidr { get; set; }
        public string Range { get; set; }
        public string Notes { get; set; }
    }

    public sealed class LastOctetBinaryRow
    {
        public int Prefix { get; set; }
        public string PrefixText { get { return "/" + Prefix; } }
        public int DecimalMask { get; set; }
        public string BinaryMask { get; set; }
        public int Addresses { get; set; }
        public int Wildcard { get; set; }
    }

    /// <summary>
    /// Computes all IPv4 CIDR subnet tables in code (no copied cheat-sheet strings, zero typo risk).
    /// </summary>
    public static class CidrReference
    {
        public static IList<CidrRow> BuildTable()
        {
            List<CidrRow> rows = new List<CidrRow>(33);
            for (int p = 0; p <= 32; p++)
            {
                uint mask = p == 0 ? 0u : (0xFFFFFFFFu << (32 - p));
                uint wildcard = ~mask;
                ulong addresses = 1UL << (32 - p);
                rows.Add(new CidrRow
                {
                    Prefix = p,
                    SubnetMask = FormatIPv4(mask),
                    AddressCount = addresses,
                    WildcardMask = FormatIPv4(wildcard)
                });
            }
            return rows;
        }

        public static IList<PrivateRangeRow> BuildPrivateRanges()
        {
            return new List<PrivateRangeRow>
            {
                new PrivateRangeRow
                {
                    Label = "RFC 1918 (Class A)",
                    Cidr = "10.0.0.0/8",
                    Range = "10.0.0.0 - 10.255.255.255",
                    Notes = "16,777,216 addresses (industrial/enterprise LANs)"
                },
                new PrivateRangeRow
                {
                    Label = "RFC 1918 (Class B)",
                    Cidr = "172.16.0.0/12",
                    Range = "172.16.0.0 - 172.31.255.255",
                    Notes = "1,048,576 addresses"
                },
                new PrivateRangeRow
                {
                    Label = "RFC 1918 (Class C)",
                    Cidr = "192.168.0.0/16",
                    Range = "192.168.0.0 - 192.168.255.255",
                    Notes = "65,536 addresses (common equipment defaults)"
                },
                new PrivateRangeRow
                {
                    Label = "Loopback (Localhost)",
                    Cidr = "127.0.0.0/8",
                    Range = "127.0.0.0 - 127.255.255.255",
                    Notes = "This computer only (127.0.0.1)"
                }
            };
        }

        public static IList<LastOctetBinaryRow> BuildLastOctetBinaryTable()
        {
            List<LastOctetBinaryRow> rows = new List<LastOctetBinaryRow>(9);
            for (int p = 24; p <= 32; p++)
            {
                int hostBits = 32 - p;
                int mask = hostBits == 8 ? 0 : (0xFF << hostBits) & 0xFF;
                int wildcard = (~mask) & 0xFF;
                int addresses = 1 << hostBits;
                rows.Add(new LastOctetBinaryRow
                {
                    Prefix = p,
                    DecimalMask = mask,
                    BinaryMask = Convert.ToString(mask, 2).PadLeft(8, '0'),
                    Addresses = addresses,
                    Wildcard = wildcard
                });
            }
            return rows;
        }

        public static string FormatIPv4(uint value)
        {
            return ((value >> 24) & 0xFF) + "." +
                   ((value >> 16) & 0xFF) + "." +
                   ((value >> 8) & 0xFF) + "." +
                   (value & 0xFF);
        }
    }
}
