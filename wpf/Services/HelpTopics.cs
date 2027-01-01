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
            pdf.CenterContentVertically = true;
            pdf.AddTitle("What is this app actually doing?", "IPbind Help Guide");
            IList<HelpBlock> blocks = HelpContent.WhatBlocks();
            List<string> calloutParas = new List<string>();
            calloutParas.Add(blocks[1].Text);
            calloutParas.Add(blocks[2].Text);
            pdf.AddCallout(blocks[0].Text, calloutParas);

            double diagramW = pdf.UsableWidth;
            double diagramH = HelpDiagramPdf.HeightForWidth(diagramW);
            pdf.BeginPageIfNeeded(diagramH + 46);
            double top = pdf.CursorY;
            HelpDiagramPdf.Draw(pdf, pdf.LeftMargin, top, diagramW);
            pdf.SetCursor(top - diagramH - 14);
            string caption = blocks[4].Text;
            double capW = SimplePdfWriter.TextWidth(caption, "F1", 9);
            pdf.DrawRawText("F1", 9, pdf.LeftMargin + (pdf.UsableWidth - capW) / 2.0, pdf.CursorY, caption, "0.35 0.35 0.35");
            pdf.MoveCursor(-16);
            DrawLegend(pdf, blocks[5].Text, blocks[6].Text);
            pdf.MoveCursor(-10);

            for (int i = 7; i < blocks.Count; i++)
            {
                HelpBlock b = blocks[i];
                if (b.Kind == HelpBlockKind.SectionHeading)
                {
                    if (b.PageBreakBefore) pdf.ForceNewPage();
                    else if (pdf.CursorY < pdf.PageTop - 1) pdf.MoveCursor(-9);
                    pdf.AddSectionBand(b.Text);
                }
                else if (b.Kind == HelpBlockKind.Italic) { pdf.AddItalicParagraph(b.Text); if (i + 1 < blocks.Count && blocks[i + 1].Kind != HelpBlockKind.SectionHeading) pdf.MoveCursor(-4); }
                else if (b.Kind == HelpBlockKind.Paragraph) { pdf.AddBodyParagraph(b.Text); if (i + 1 < blocks.Count && blocks[i + 1].Kind != HelpBlockKind.SectionHeading) pdf.MoveCursor(-4); }
            }
            return pdf.BuildBytes();
        }

        static void DrawLegend(SimplePdfWriter pdf, string laptop, string equipment)
        {
            double y = pdf.CursorY;
            double total = 22 + 6 + SimplePdfWriter.TextWidth(laptop, "F1", 9) + 22 + 22 + 6 + SimplePdfWriter.TextWidth(equipment, "F1", 9);
            double x = pdf.LeftMargin + (pdf.UsableWidth - total) / 2.0;
            pdf.AppendRaw(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "0.098 0.353 0.627 rg {0:F1} {1:F1} 22 12 re f\n", x, y - 2));
            pdf.Track(y - 2, y + 10);
            pdf.DrawRawText("F1", 9, x + 28, y, laptop, "0.102 0.102 0.102");
            double x2 = x + 28 + SimplePdfWriter.TextWidth(laptop, "F1", 9) + 22;
            pdf.AppendRaw(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "0.098 0.353 0.627 RG 1.2 w {0:F1} {1:F1} 22 12 re S 0 G\n", x2, y - 2));
            pdf.DrawRawText("F1", 9, x2 + 28, y, equipment, "0.102 0.102 0.102");
            pdf.MoveCursor(-16);
        }

        public static byte[] BuildCidrPdfBytes()
        {
            SimplePdfWriter pdf = new SimplePdfWriter();
            pdf.AddTitle(
                "CIDR Notation & IPv4 Subnet Reference",
                "IPbind Help Guide - Offline printable reference");

            pdf.AddSectionBand(HelpContent.CidrHeadingMeaning);
            pdf.AddParagraph(HelpContent.CidrPara1);
            pdf.AddParagraph(HelpContent.CidrPara2);

            pdf.AddSectionBand(HelpContent.CidrHeadingGateway);
            pdf.AddParagraph(HelpContent.CidrGateway1);
            pdf.AddParagraph(HelpContent.CidrGateway2);

            pdf.AddSectionBand(HelpContent.CidrHeadingPrivate);
            List<string[]> privRows = new List<string[]>();
            foreach (PrivateRangeRow r in CidrReference.BuildPrivateRanges())
                privRows.Add(new string[] { r.Cidr, r.Range, r.Label, r.Notes });
            pdf.CenterContentVertically = true;
            pdf.AddTable(
                new string[] { "CIDR", "Address Range", "Type", "Notes" },
                privRows,
                new double[] { 78, 147, 105, 228 },
                new int[] { 0, 0, 0, 0 },
                1);

            pdf.AddSectionBand(HelpContent.CidrHeadingBinary);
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
                new double[] { 111.6, 111.6, 111.6, 111.6, 111.6 },
                new int[] { 2, 2, 2, 2, 2 });

            pdf.AddSectionBand(HelpContent.CidrHeadingChart);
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
                new string[] { "Prefix", "Subnet Mask", "Number of Addresses", "Wildcard" },
                leftRows,
                rightRows,
                new double[] { 32, 68, 104, 73 },
                new int[] { 0, 0, 1, 1 },
                4);

            return pdf.BuildBytes();
        }
    }
}
