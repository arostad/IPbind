using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace IPbind.Wpf.Services
{
    /// <summary>
    /// Minimal offline PDF 1.4 writer with standard Type1 fonts (Helvetica, Helvetica-Bold),
    /// wrapped paragraphs, ruled tables with wrapped cells, and side-by-side tables.
    /// Zero third-party dependencies. Vector text only.
    /// </summary>
    public sealed class SimplePdfWriter
    {
        const double PageWidth = 612.0;   // US Letter 8.5 in
        const double PageHeight = 792.0;  // US Letter 11 in
        const double MarginLeft = 27.0;
        const double MarginRight = 27.0;
        const double MarginTop = 40.5;    // Baseline: the 18 pt title extends 13.5 pt above it, leaving a 27 pt visual top gap.
        const double MarginBottom = 32.0;
        const double ContentWidth = PageWidth - MarginLeft - MarginRight;
        const double CellPad = 5.0;
        const double TableSize = 9.0;
        const double TableLine = 10.2;

        // Accent #195AA0 and near-black body text.
        const string AccentRg = "0.098 0.353 0.627";
        const string BodyRg = "0.102 0.102 0.102";
        const string RuleG = "0.80 G";

        readonly List<StringBuilder> pages = new List<StringBuilder>();
        StringBuilder current;
        double y;

        public int PageCount { get { return pages.Count; } }

        public SimplePdfWriter()
        {
            NewPage();
        }

        void NewPage()
        {
            current = new StringBuilder();
            pages.Add(current);
            y = PageHeight - MarginTop;
        }

        void EnsureSpace(double needed)
        {
            if (y - needed < MarginBottom) NewPage();
        }

        public void AddTitle(string text, string subtitle = null)
        {
            EnsureSpace(42);
            DrawText("F2", 18, MarginLeft, y, text, AccentRg);
            y -= 19;
            if (!string.IsNullOrEmpty(subtitle))
            {
                DrawText("F1", 10, MarginLeft, y, subtitle, BodyRg);
                y -= 13;
            }
            // Thin accent rule under the header.
            current.AppendFormat(CultureInfo.InvariantCulture,
                "{0} RG 1.2 w {1:F1} {2:F1} m {3:F1} {2:F1} l S 0 G\n", AccentRg, MarginLeft, y + 4, PageWidth - MarginRight);
            y -= 8;
        }

        public void AddHeading(string text)
        {
            // Keep a heading with at least the start of the content under it.
            EnsureSpace(232);
            y -= 5;
            DrawText("F2", 11.5, MarginLeft, y, text, AccentRg);
            y -= 14;
        }

        public void AddParagraph(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            List<string> lines = WrapToWidth(text, "F1", 10, ContentWidth);
            foreach (string line in lines)
            {
                EnsureSpace(13);
                DrawText("F1", 10, MarginLeft, y, line, BodyRg);
                y -= 12.2;
            }
            y -= 2;
        }

        /// <summary>Draws a table across the full content width. Numeric columns can be right aligned.</summary>
        public void AddTable(string[] headers, IList<string[]> rows, double[] colWidths, int[] align)
        {
            double total = Sum(colWidths);
            if (Math.Abs(total - ContentWidth) > 0.5)
                throw new ArgumentException("Table columns must span the content width.");
            DrawTable(MarginLeft, headers, rows, colWidths, align);
            y -= 6;
        }

        /// <summary>Draws two tables side by side, starting at the same height.</summary>
        public void AddTablePair(string[] headers, IList<string[]> leftRows, IList<string[]> rightRows, double[] colWidths, int[] align, double gap)
        {
            double half = Sum(colWidths);
            if (Math.Abs(half * 2 + gap - ContentWidth) > 0.5)
                throw new ArgumentException("Side-by-side tables must span the content width.");
            int rows = Math.Max(leftRows.Count, rightRows.Count);
            double pairHeight = 15.5 + rows * (TableLine + 1.6);
            EnsureSpace(pairHeight);
            double startY = y;
            DrawTable(MarginLeft, headers, leftRows, colWidths, align);
            double leftEnd = y;
            y = startY;
            DrawTable(MarginLeft + half + gap, headers, rightRows, colWidths, align);
            y = Math.Min(leftEnd, y) - 6;
        }

        void DrawTable(double left, string[] headers, IList<string[]> rows, double[] colWidths, int[] align)
        {
            DrawTableHeader(left, headers, colWidths, align);
            foreach (string[] row in rows)
            {
                List<string>[] cellLines = new List<string>[colWidths.Length];
                int maxLines = 1;
                for (int c = 0; c < colWidths.Length; c++)
                {
                    string text = c < row.Length ? (row[c] ?? "") : "";
                    cellLines[c] = WrapToWidth(text, "F1", TableSize, colWidths[c] - 2 * CellPad);
                    if (cellLines[c].Count > maxLines) maxLines = cellLines[c].Count;
                }
                double rowHeight = maxLines * TableLine + 1.6;
                if (y - rowHeight < MarginBottom)
                {
                    NewPage();
                    DrawTableHeader(left, headers, colWidths, align);
                }
                double x = left;
                for (int c = 0; c < colWidths.Length; c++)
                {
                    for (int li = 0; li < cellLines[c].Count; li++)
                    {
                        string line = cellLines[c][li];
                        double tx = x + CellPad;
                        if (align != null && c < align.Length && align[c] == 1)
                            tx = x + colWidths[c] - CellPad - TextWidth(line, "F1", TableSize);
                        else if (align != null && c < align.Length && align[c] == 2)
                            tx = x + (colWidths[c] - TextWidth(line, "F1", TableSize)) / 2.0;
                        DrawText("F1", TableSize, tx, y - li * TableLine, line, BodyRg);
                    }
                    x += colWidths[c];
                }
                double ruleY = y - (maxLines - 1) * TableLine - 3;
                DrawRule(left, ruleY, left + Sum(colWidths));
                y -= rowHeight;
            }
        }

        void DrawTableHeader(double left, string[] headers, double[] colWidths, int[] align)
        {
            EnsureSpace(34);
            double totalW = Sum(colWidths);
            current.AppendFormat(CultureInfo.InvariantCulture,
                "{0} rg {1:F1} {2:F1} {3:F1} 16 re f 0 g\n", AccentRg, left, y - 4.5, totalW);
            double x = left;
            for (int c = 0; c < colWidths.Length && c < headers.Length; c++)
            {
                string h = headers[c] ?? "";
                double tx = x + CellPad;
                if (align != null && c < align.Length && align[c] == 1)
                    tx = x + colWidths[c] - CellPad - TextWidth(h, "F2", TableSize);
                else if (align != null && c < align.Length && align[c] == 2)
                    tx = x + (colWidths[c] - TextWidth(h, "F2", TableSize)) / 2.0;
                DrawText("F2", TableSize, tx, y, h, "1 1 1");
                x += colWidths[c];
            }
            y -= 15.5;
        }

        void DrawText(string fontKey, double size, double x, double yPos, string text, string rgb)
        {
            current.AppendFormat(CultureInfo.InvariantCulture,
                "{0} rg BT /{1} {2:F1} Tf {3:F1} {4:F1} Td ({5}) Tj ET 0 g\n",
                rgb, fontKey, size, x, yPos, EscapePdfText(text ?? ""));
        }

        void DrawRule(double x1, double y1, double x2)
        {
            current.AppendFormat(CultureInfo.InvariantCulture,
                "{0} 0.4 w {1:F1} {2:F1} m {3:F1} {2:F1} l S 0 G\n", RuleG, x1, y1, x2);
        }

        public byte[] BuildBytes()
        {
            int totalPages = pages.Count;
            List<string> objects = new List<string>();
            objects.Add("<< /Type /Catalog /Pages 2 0 R >>");

            StringBuilder kids = new StringBuilder();
            for (int i = 0; i < totalPages; i++)
            {
                if (i > 0) kids.Append(' ');
                kids.Append((6 + i * 2) + " 0 R");
            }
            objects.Add("<< /Type /Pages /Kids [" + kids + "] /Count " + totalPages + " >>");
            objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
            objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>");
            objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");

            for (int i = 0; i < totalPages; i++)
            {
                int pageObj = 6 + i * 2;
                int contentObj = pageObj + 1;
                string footer = string.Format(CultureInfo.InvariantCulture,
                    "{0} rg BT /F1 8.5 Tf {1:F1} 14 Td (IPbind v{2} - Page {3} of {4}) Tj ET 0 g\n",
                    BodyRg, MarginLeft, BuildInfo.DisplayVersion, i + 1, totalPages);
                string stream = pages[i].ToString() + footer;
                byte[] streamBytes = Encoding.ASCII.GetBytes(stream);

                objects.Add(string.Format(CultureInfo.InvariantCulture,
                    "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {0:F0} {1:F0}] /Resources << /Font << /F1 3 0 R /F2 4 0 R /F3 5 0 R >> >> /Contents {2} 0 R >>",
                    PageWidth, PageHeight, contentObj));
                objects.Add("<< /Length " + streamBytes.Length + " >>\nstream\n" + stream + "endstream");
            }

            using (MemoryStream ms = new MemoryStream())
            {
                WriteAscii(ms, "%PDF-1.4\n");
                List<long> offsets = new List<long>();
                for (int i = 0; i < objects.Count; i++)
                {
                    offsets.Add(ms.Position);
                    WriteAscii(ms, (i + 1) + " 0 obj\n" + objects[i] + "\nendobj\n");
                }
                long xrefPos = ms.Position;
                WriteAscii(ms, "xref\n0 " + (objects.Count + 1) + "\n");
                WriteAscii(ms, "0000000000 65535 f \n");
                foreach (long off in offsets)
                    WriteAscii(ms, off.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
                WriteAscii(ms, "trailer\n<< /Size " + (objects.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xrefPos + "\n%%EOF\n");
                return ms.ToArray();
            }
        }

        public void SaveTo(string path)
        {
            File.WriteAllBytes(path, BuildBytes());
        }

        static void WriteAscii(Stream s, string text)
        {
            byte[] b = Encoding.ASCII.GetBytes(text);
            s.Write(b, 0, b.Length);
        }

        static double Sum(double[] vals)
        {
            double t = 0;
            foreach (double v in vals) t += v;
            return t;
        }

        // Adobe Helvetica / Helvetica-Bold widths for ASCII 32..126, in 1/1000 em.
        static readonly int[] Helv = {
            278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,
            556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
            1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,
            667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
            333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,
            556,556,333,500,278,556,500,722,500,500,500,334,260,334,584 };
        static readonly int[] HelvBold = {
            278,333,474,556,556,889,722,238,333,333,389,584,278,333,278,278,
            556,556,556,556,556,556,556,556,556,556,333,333,584,584,584,611,
            975,722,722,722,722,667,611,778,722,278,556,722,611,833,722,778,
            667,778,722,667,611,722,667,944,667,667,611,333,278,333,584,556,
            333,556,611,556,611,556,333,611,611,278,278,556,278,889,611,611,
            611,611,389,556,333,611,556,778,556,556,500,389,280,389,584 };

        public static double TextWidth(string text, string fontKey, double size)
        {
            int[] w = fontKey == "F2" ? HelvBold : Helv;
            // Measure the glyphs that are actually drawn. EscapePdfText adds a
            // backslash before parentheses, and those backslashes are not glyphs.
            string s = text ?? "";
            double total = 0;
            foreach (char ch in s)
            {
                int i = ch - 32;
                total += (i >= 0 && i < w.Length) ? w[i] : 556;
            }
            return total * size / 1000.0;
        }

        static List<string> WrapToWidth(string text, string fontKey, double size, double maxWidth)
        {
            List<string> lines = new List<string>();
            string[] words = (text ?? "").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            StringBuilder cur = new StringBuilder();
            foreach (string w in words)
            {
                string candidate = cur.Length == 0 ? w : cur + " " + w;
                if (cur.Length > 0 && TextWidth(candidate, fontKey, size) > maxWidth)
                {
                    lines.Add(cur.ToString());
                    cur.Length = 0;
                    cur.Append(w);
                }
                else
                {
                    cur.Length = 0;
                    cur.Append(candidate);
                }
            }
            lines.Add(cur.ToString());
            return lines;
        }

        static string EscapePdfText(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                if (ch == '\\' || ch == '(' || ch == ')') { sb.Append('\\'); sb.Append(ch); }
                else if (ch >= 32 && ch <= 126) sb.Append(ch);
                else if (ch == '\u2013' || ch == '\u2014') sb.Append('-');
                else if (ch == '\u2018' || ch == '\u2019') sb.Append('\'');
                else if (ch == '\u201C' || ch == '\u201D') sb.Append('"');
                else sb.Append(' ');
            }
            return sb.ToString();
        }
    }
}
