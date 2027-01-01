using System;
using System.Globalization;
using System.Text;

namespace IPbind.Wpf.Services
{
    /// <summary>
    /// Vector copy of HelpNetworkDiagram for PDF export.
    /// Coordinates match the Help view diagram (660 x 522 design units).
    /// </summary>
    public static class HelpDiagramPdf
    {
        public const double DesignW = 660;
        public const double DesignH = 522;
        const string Accent = "0.098 0.353 0.627";
        const string Ink = "0.102 0.102 0.102";
        const string Muted = "0.40 0.40 0.40";
        const string Line = "0.75 0.75 0.75";
        const string Surface = "0.96 0.96 0.97";
        const string Chrome = "0.93 0.94 0.95";

        public static double HeightForWidth(double width)
        {
            return DesignH * (width / DesignW);
        }

        public static void Draw(SimplePdfWriter pdf, double left, double top, double width)
        {
            double scale = width / DesignW;
            double height = DesignH * scale;
            // PDF user space is bottom-up. Map design y downward from top.
            StringBuilder sb = new StringBuilder();
            sb.Append("q\n");
            sb.AppendFormat(CultureInfo.InvariantCulture, "1 0 0 1 {0:F2} {1:F2} cm\n", left, top - height);
            sb.AppendFormat(CultureInfo.InvariantCulture, "{0:F4} 0 0 {1:F4} 0 0 cm\n", scale, scale);

            DrawApp(sb);
            DrawBranches(sb);
            sb.Append("Q\n");
            pdf.AppendRaw(sb.ToString());
            pdf.Track(top - height, top);
        }

        static double Y(double designY) { return DesignH - designY; }

        static void Rect(StringBuilder sb, double x, double y, double w, double h, string fill, string stroke, double sw)
        {
            double py = Y(y + h);
            if (fill != null)
                sb.AppendFormat(CultureInfo.InvariantCulture, "{0} rg {1:F2} {2:F2} {3:F2} {4:F2} re f\n", fill, x, py, w, h);
            if (stroke != null)
                sb.AppendFormat(CultureInfo.InvariantCulture, "{0} RG {1:F2} w {2:F2} {3:F2} {4:F2} {5:F2} re S\n", stroke, sw, x, py, w, h);
        }

        static void Seg(StringBuilder sb, double x1, double y1, double x2, double y2)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "{0} RG 1.6 w {1:F2} {2:F2} m {3:F2} {4:F2} l S\n", Accent, x1, Y(y1), x2, Y(y2));
        }

        static void Text(StringBuilder sb, string font, double size, double x, double yTop, string text, string rgb)
        {
            // yTop is design top of the text; baseline is about 0.75em below.
            double baseline = Y(yTop + size * 0.8);
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "{0} rg BT /{1} {2:F2} Tf {3:F2} {4:F2} Td ({5}) Tj ET\n",
                rgb, font, size, x, baseline, Esc(text));
        }

        static void CenterText(StringBuilder sb, string font, double size, double cx, double yTop, string text, string rgb)
        {
            double w = SimplePdfWriter.TextWidth(text, font == "F2" ? "F2" : "F1", size);
            Text(sb, font, size, cx - w / 2, yTop, text, rgb);
        }

        static string Esc(string s)
        {
            return (s ?? "").Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
        }

        static void DrawApp(StringBuilder sb)
        {
            double x = 36, y = 0, w = 588, h = 322;
            Rect(sb, x, y, w, h, "1 1 1", Line, 1);
            Rect(sb, x + 1, y + 1, w - 2, 16, Chrome, null, 0);
            Text(sb, "F1", 8, x + 8, y + 3, "IPbind Beta v" + BuildInfo.DisplayVersion, Muted);
            Text(sb, "F1", 8, x + w - 46, y + 3, "-  []  x", Muted);
            CenterText(sb, "F2", 17, x + w / 2, y + 20, "IPbind Beta", Ink);
            CenterText(sb, "F3", 8, x + w / 2, y + 41, "Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges", Muted);

            Rect(sb, x + 10, y + 55, w - 20, 26, Surface, Line, 0.8);
            Text(sb, "F2", 8.5, x + 18, y + 57, "No static addresses on CableSpike-LAN", Ink);
            Text(sb, "F1", 7.5, x + 18, y + 68, "Safe to plug into a live network.", Muted);

            Text(sb, "F2", 8.5, x + 10, y + 88, "1    Select your LAN interface", Ink);
            Rect(sb, x + 158, y + 86, 268, 16, Surface, Line, 0.8);
            Text(sb, "F1", 7.5, x + 162, y + 89, "CableSpike-LAN - Intel(R) I210 Gigabit Network Connection (Up)", Ink);
            Rect(sb, x + 432, y + 86, 50, 16, Surface, Line, 0.8);
            Text(sb, "F1", 7.5, x + 440, y + 89, "Refresh", Ink);
            Text(sb, "F1", 7.5, x + 158, y + 105, "[ ]  Show all adapters (include virtual / cellular / VPN)", Muted);
            Text(sb, "F1", 7.5, x + 390, y + 105, "[x]  Keep DHCP", Ink);

            Text(sb, "F2", 8.5, x + 10, y + 122, "2    IP addresses to bind", Ink);
            Text(sb, "F1", 7, x + 10, y + 134, "One per line, CIDR", Muted);
            Rect(sb, x + 10, y + 146, 138, 72, "1 1 1", Line, 0.8);
            string[] shown = { "10.10.10.98/24", "192.168.1.98/24", "192.168.0.98/24" };
            for (int i = 0; i < shown.Length; i++)
                Text(sb, "F1", 8, x + 16, y + 150 + i * 11, shown[i], Ink);
            string[] faint = { "192.168.2.98/24", "192.168.4.98/24", "192.168.255.98/24" };
            for (int i = 0; i < faint.Length; i++)
                Text(sb, "F1", 8, x + 16, y + 183 + i * 11, faint[i], "0.75 0.75 0.75");

            Rect(sb, x + 10, y + 222, 64, 15, Surface, Line, 0.8);
            Text(sb, "F1", 7.5, x + 16, y + 225, "Save List", Ink);
            Rect(sb, x + 78, y + 222, 70, 15, Surface, Line, 0.8);
            Text(sb, "F1", 7, x + 82, y + 225, "Restore Defaults", Ink);

            Text(sb, "F2", 8.5, x + 10, y + 241, "3    Apply or return to DHCP", Ink);
            Rect(sb, x + 10, y + 255, 138, 22, "0.180 0.490 0.196", null, 0);
            CenterText(sb, "F2", 11, x + 10 + 69, y + 260, "Apply Static IPs", "1 1 1");
            Rect(sb, x + 10, y + 280, 138, 22, Accent, null, 0);
            CenterText(sb, "F2", 11, x + 10 + 69, y + 285, "Return to DHCP", "1 1 1");

            Rect(sb, x + 158, y + 122, 418, 180, "0.98 0.98 0.98", Line, 0.8);
            Text(sb, "F2", 8, x + 168, y + 126, "Console output", Ink);
            Rect(sb, x + 534, y + 125, 34, 13, Surface, Line, 0.8);
            Text(sb, "F1", 7, x + 538, y + 127, "Clear", Ink);
            Text(sb, "F1", 7.5, x + 168, y + 146, "15:43:03  INFO   Listed 2 interface(s) (wired only).", Muted);
            Text(sb, "F1", 7.5, x + 168, y + 158, "15:43:03  INFO   IPbind Beta v" + BuildInfo.DisplayVersion + " started. Select an interface,", Muted);
            Text(sb, "F1", 7.5, x + 168, y + 170, "                 edit the list if needed, then Apply or revert.", Muted);

            Rect(sb, x + 1, y + h - 17, w - 2, 16, Chrome, null, 0);
            Text(sb, "F1", 7.5, x + 10, y + h - 14, "Ready.", Muted);
            string[] foot = { "About", "Help", "Settings" };
            for (int i = 0; i < foot.Length; i++)
            {
                Rect(sb, x + w - 158 + i * 50, y + h - 15, 46, 12, Surface, Line, 0.6);
                Text(sb, "F1", 7, x + w - 150 + i * 50, y + h - 13, foot[i], Ink);
            }
        }

        static void DrawBranches(StringBuilder sb)
        {
            double[] cx = { 118, 330, 542 };
            Seg(sb, 330, 322, 330, 344);
            Seg(sb, cx[0], 344, cx[2], 344);
            string[] laptop = { "10.10.10.98", "192.168.1.98", "192.168.0.98" };
            string[][] equip = {
                new string[] { "10.10.10.5", "10.10.10.20" },
                new string[] { "192.168.1.10" },
                new string[] { "192.168.0.50", "192.168.0.20" }
            };
            string[][] names = {
                new string[] { "Signal Controller", "Xing Controller" },
                new string[] { "Operator Panel" },
                new string[] { "VFD", "PLC" }
            };
            string[][] kinds = {
                new string[] { "controller", "xing" },
                new string[] { "panel" },
                new string[] { "vfd", "plc" }
            };
            for (int i = 0; i < 3; i++)
            {
                Seg(sb, cx[i], 344, cx[i], 360);
                Chip(sb, cx[i], 360, laptop[i]);
                if (equip[i].Length == 1)
                {
                    Seg(sb, cx[i], 386, cx[i], 414);
                    Icon(sb, cx[i], 414, kinds[i][0]);
                    DeviceIp(sb, cx[i], 462, equip[i][0]);
                    CenterText(sb, "F1", 10.5, cx[i], 488, names[i][0], Muted);
                }
                else
                {
                    double left = cx[i] - 58;
                    double right = cx[i] + 58;
                    Seg(sb, cx[i], 386, cx[i], 400);
                    Seg(sb, left, 400, right, 400);
                    Seg(sb, left, 400, left, 414);
                    Seg(sb, right, 400, right, 414);
                    Icon(sb, left, 414, kinds[i][0]);
                    Icon(sb, right, 414, kinds[i][1]);
                    DeviceIp(sb, left, 462, equip[i][0]);
                    DeviceIp(sb, right, 462, equip[i][1]);
                    CenterText(sb, "F1", 10.5, left, 488, names[i][0], Muted);
                    CenterText(sb, "F1", 10.5, right, 488, names[i][1], Muted);
                }
            }
        }

        static void Chip(StringBuilder sb, double cx, double top, string text)
        {
            Rect(sb, cx - 62, top, 124, 26, Accent, null, 0);
            CenterText(sb, "F1", 12, cx, top + 7, text, "1 1 1");
        }

        static void DeviceIp(StringBuilder sb, double cx, double top, string text)
        {
            Rect(sb, cx - 51, top, 102, 22, Surface, Accent, 1.25);
            CenterText(sb, "F1", 12, cx, top + 5, text, Accent);
        }

        static void Icon(StringBuilder sb, double cx, double top, string kind)
        {
            double x = cx - 22;
            double y = top;
            sb.AppendFormat(CultureInfo.InvariantCulture, "{0} RG 1.3 w\n", Accent);
            if (kind == "xing")
            {
                LineIcon(sb, x + 16, y + 29, x + 16, y + 12);
                LineIcon(sb, x + 6, y + 4, x + 26, y + 16);
                LineIcon(sb, x + 26, y + 4, x + 6, y + 16);
                LineIcon(sb, x + 10, y + 29, x + 22, y + 29);
                return;
            }
            Rect(sb, x + 4, y + 3, 24, 25, null, Accent, 1.3);
            if (kind == "vfd")
            {
                Rect(sb, x + 10, y + 7, 12, 6, null, Accent, 1.1);
                sb.AppendFormat(CultureInfo.InvariantCulture,
                    "{0:F2} {1:F2} m {2:F2} {3:F2} l S\n", x + 16, Y(y + 21), x + 19, Y(y + 18));
            }
            else if (kind == "plc")
            {
                Rect(sb, x + 11, y + 11, 10, 7, null, Accent, 1.1);
            }
            else
            {
                Rect(sb, x + 7, y + 8, 14, 8, null, Accent, 1.1);
            }
        }

        static void LineIcon(StringBuilder sb, double x1, double y1, double x2, double y2)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture,
                "{0:F2} {1:F2} m {2:F2} {3:F2} l S\n", x1, Y(y1), x2, Y(y2));
        }
    }
}
