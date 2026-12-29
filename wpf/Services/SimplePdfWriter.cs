using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace IPbind.Wpf.Services
{
    /// <summary>
    /// Minimal offline PDF 1.4 writer with standard Type1 fonts (Helvetica, Helvetica-Bold, Courier),
    /// wrapped paragraphs, ruled tables, and automatic pagination. Zero third-party dependencies.
    /// </summary>
    public sealed class SimplePdfWriter
    {
        const double PageWidth = 612.0;   // US Letter 8.5 in
        const double PageHeight = 792.0;  // US Letter 11 in
        const double MarginLeft = 48.0;
        const double MarginRight = 48.0;
        const double MarginTop = 48.0;
        const double MarginBottom = 52.0;

        readonly List<StringBuilder> pages = new List<StringBuilder>();
        StringBuilder current;
        double y;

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
            DrawText("F2", 18, MarginLeft, y, text);
            y -= 20;
            if (!string.IsNullOrEmpty(subtitle))
            {
                DrawText("F1", 10, MarginLeft, y, subtitle);
                y -= 16;
            }
            DrawLine(MarginLeft, y + 6, PageWidth - MarginRight, y + 6, 0.8);
            y -= 10;
        }

        public void AddHeading(string text)
        {
            EnsureSpace(28);
            y -= 6;
            DrawText("F2", 12, MarginLeft, y, text);
            y -= 16;
        }

        public void AddParagraph(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            List<string> lines = WrapText(text, 88);
            foreach (string line in lines)
            {
                EnsureSpace(14);
                DrawText("F1", 10, MarginLeft, y, line);
                y -= 13.5;
            }
            y -= 4;
        }

        public void AddTable(string[] headers, IList<string[]> rows, double[] colWidths, bool monoBody = true)
        {
            if (headers == null || rows == null || colWidths == null) return;
            DrawTableHeader(headers, colWidths);
            string bodyFont = monoBody ? "F3" : "F1";
            double bodySize = monoBody ? 8.5 : 9.0;
            double rowHeight = 13.0;

            foreach (string[] row in rows)
            {
                if (y - rowHeight < MarginBottom)
                {
                    NewPage();
                    DrawTableHeader(headers, colWidths);
                }
                double x = MarginLeft;
                for (int c = 0; c < colWidths.Length && c < row.Length; c++)
                {
                    DrawText(bodyFont, bodySize, x + 3, y, row[c] ?? "");
                    x += colWidths[c];
                }
                DrawLine(MarginLeft, y - 3.5, MarginLeft + Sum(colWidths), y - 3.5, 0.25);
                y -= rowHeight;
            }
            y -= 8;
        }

        void DrawTableHeader(string[] headers, double[] colWidths)
        {
            EnsureSpace(24);
            double totalW = Sum(colWidths);
            current.AppendFormat(CultureInfo.InvariantCulture,
                "0.93 g {0:F1} {1:F1} {2:F1} 15 re f 0 g\n", MarginLeft, y - 4, totalW);
            double x = MarginLeft;
            for (int c = 0; c < colWidths.Length && c < headers.Length; c++)
            {
                DrawText("F2", 9, x + 3, y, headers[c] ?? "");
                x += colWidths[c];
            }
            DrawLine(MarginLeft, y - 4, MarginLeft + totalW, y - 4, 0.7);
            y -= 16;
        }

        void DrawText(string fontKey, double size, double x, double yPos, string text)
        {
            current.AppendFormat(CultureInfo.InvariantCulture,
                "BT /{0} {1:F1} Tf {2:F1} {3:F1} Td ({4}) Tj ET\n",
                fontKey, size, x, yPos, EscapePdfText(text ?? ""));
        }

        void DrawLine(double x1, double y1, double x2, double y2, double width)
        {
            current.AppendFormat(CultureInfo.InvariantCulture,
                "0.75 G {0:F2} w {1:F1} {2:F1} m {3:F1} {4:F1} l S 0 G\n",
                width, x1, y1, x2, y2);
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
            objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>");

            for (int i = 0; i < totalPages; i++)
            {
                int pageObj = 6 + i * 2;
                int contentObj = pageObj + 1;
                string footer = string.Format(CultureInfo.InvariantCulture,
                    "BT /F1 8 Tf {0:F1} 26 Td (IPbind v{1} - Page {2} of {3}) Tj ET\n",
                    MarginLeft, BuildInfo.DisplayVersion, i + 1, totalPages);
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

        static List<string> WrapText(string text, int maxChars)
        {
            List<string> lines = new List<string>();
            foreach (string para in text.Replace("\r", "").Split('\n'))
            {
                string[] words = para.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                StringBuilder cur = new StringBuilder();
                foreach (string w in words)
                {
                    if (cur.Length > 0 && cur.Length + 1 + w.Length > maxChars)
                    {
                        lines.Add(cur.ToString());
                        cur.Length = 0;
                    }
                    if (cur.Length > 0) cur.Append(' ');
                    cur.Append(w);
                }
                lines.Add(cur.ToString());
            }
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
