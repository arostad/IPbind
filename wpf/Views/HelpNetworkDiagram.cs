using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using IPbind.Wpf.Infrastructure;

namespace IPbind.Wpf.Views
{
    /// <summary>
    /// Vector illustration for "What is this app actually doing?".
    /// A simplified IPbind window feeds one adapter line, which splits into the
    /// addresses the list gives the laptop. Each of those reaches equipment in
    /// the same range. Drawn with paths so it stays sharp at high DPI.
    /// </summary>
    public sealed class HelpNetworkDiagram : Viewbox
    {
        const double DesignW = 660;
        const double DesignH = 522;

        public HelpNetworkDiagram()
        {
            Stretch = Stretch.Uniform;
            StretchDirection = StretchDirection.DownOnly;
            MaxWidth = DesignW;
            HorizontalAlignment = HorizontalAlignment.Center;
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;

            Canvas canvas = new Canvas { Width = DesignW, Height = DesignH };
            AutomationProperties.SetAutomationId(this, "Help.WhatDiagram");
            AutomationProperties.SetName(this, "How the address list gives your laptop an address on each equipment street");

            DrawApp(canvas);
            DrawBranches(canvas);
                        Child = canvas;
        }

        void DrawApp(Canvas c)
        {
            double x = 36, y = 0, w = 588, h = 322;
            Border win = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true
            };
            win.SetResourceReference(Border.BackgroundProperty, "BgBrush");
            win.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            Place(c, win, x, y);

            Border bar = new Border { Width = w - 2, Height = 16, CornerRadius = new CornerRadius(4, 4, 0, 0) };
            bar.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            Place(c, bar, x + 1, y + 1);
            Place(c, LabelText("IPbind Beta v2.3.168b", 8, "MutedTextBrush", false), x + 8, y + 2);
            Place(c, LabelText("–   □   ×", 8, "MutedTextBrush", false), x + w - 46, y + 2);

            TextBlock appTitle = LabelText("IPbind Beta", 17, "TextBrush", true);
            appTitle.Width = w;
            appTitle.TextAlignment = TextAlignment.Center;
            Place(c, appTitle, x, y + 20);

            TextBlock sub = LabelText("Static IP Binder for easily accessing air-gapped equipment spread across multiple IP ranges", 8, "MutedTextBrush", false);
            sub.FontStyle = FontStyles.Italic;
            sub.Width = w;
            sub.TextAlignment = TextAlignment.Center;
            Place(c, sub, x, y + 41);

            Border banner = new Border
            {
                Width = w - 20,
                Height = 26,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 1, 6, 1)
            };
            banner.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            banner.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            StackPanel ban = new StackPanel();
            ban.Children.Add(LabelText("No static addresses on CableSpike-LAN", 8.5, "TextBrush", true));
            ban.Children.Add(LabelText("Safe to plug into a live network.", 7.5, "MutedTextBrush", false));
            banner.Child = ban;
            Place(c, banner, x + 10, y + 55);

            Place(c, LabelText("1    Select your LAN interface", 8.5, "TextBrush", true), x + 10, y + 88);
            Border combo = Field(268, 16);
            combo.Child = LabelText("CableSpike-LAN — Intel(R) I210 Gigabit Network Connection (Up)", 7.5, "TextBrush", false);
            Place(c, combo, x + 158, y + 86);
            Place(c, LabelText("▾", 8, "MutedTextBrush", false), x + 412, y + 87);
            Border refresh = Field(50, 16);
            refresh.Child = LabelText("Refresh", 7.5, "TextBrush", false);
            Place(c, refresh, x + 432, y + 86);
            Place(c, LabelText("☐  Show all adapters (include virtual / cellular / VPN)", 7.5, "MutedTextBrush", false), x + 158, y + 105);
            Place(c, LabelText("☑  Keep DHCP", 7.5, "TextBrush", false), x + 390, y + 105);

            Place(c, LabelText("2    IP addresses to bind", 8.5, "TextBrush", true), x + 10, y + 122);
            TextBlock hint = LabelText("One per line, CIDR", 7, "MutedTextBrush", false);
            Place(c, hint, x + 10, y + 134);

            Border list = Field(138, 72);
            StackPanel rows = new StackPanel { Margin = new Thickness(5, 3, 3, 2) };
            string[] shown = { "10.10.10.98/24", "192.168.1.98/24", "192.168.0.98/24" };
            foreach (string s in shown)
                rows.Children.Add(Mono(s, 8, "TextBrush"));
            string[] faintRows = { "192.168.2.98/24", "192.168.4.98/24", "192.168.255.98/24" };
            foreach (string s in faintRows)
            {
                TextBlock faint = Mono(s, 8, "MutedTextBrush");
                faint.Opacity = 0.32;
                rows.Children.Add(faint);
            }
            list.Child = rows;
            Place(c, list, x + 10, y + 146);

            Border save = Field(64, 15);
            save.Child = LabelText("Save List", 7.5, "TextBrush", false);
            Place(c, save, x + 10, y + 222);
            Border restore = Field(70, 15);
            restore.Child = LabelText("Restore Defaults", 7, "TextBrush", false);
            Place(c, restore, x + 78, y + 222);

            Place(c, LabelText("3    Apply or return to DHCP", 8.5, "TextBrush", true), x + 10, y + 241);
            AddButton(c, x + 10, y + 255, 138, 22, "Apply Static IPs", Color.FromRgb(0x2E, 0x7D, 0x32));
            AddButton(c, x + 10, y + 280, 138, 22, "Return to DHCP", Color.FromRgb(0x19, 0x5A, 0xA0));

            Border consoleBox = new Border
            {
                Width = 418,
                Height = 180,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3)
            };
            consoleBox.SetResourceReference(Border.BackgroundProperty, "ConsoleBrush");
            consoleBox.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            Place(c, consoleBox, x + 158, y + 122);
            Place(c, LabelText("Console output", 8, "TextBrush", true), x + 168, y + 126);
            Border clear = Field(34, 13);
            clear.Child = LabelText("Clear", 7, "TextBrush", false);
            Place(c, clear, x + 534, y + 125);
            string[] logs = {
                "15:43:03  INFO   Listed 2 interface(s) (wired only).",
                "15:43:03  INFO   IPbind Beta v2.3.168b started. Select an interface,",
                "                 edit the list if needed, then Apply or revert."
            };
            for (int i = 0; i < logs.Length; i++)
            {
                TextBlock lg = Mono(logs[i], 7.5, "MutedTextBrush");
                lg.Opacity = 0.72;
                Place(c, lg, x + 168, y + 146 + i * 12);
            }

            Border foot = new Border { Width = w - 2, Height = 16 };
            foot.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            Place(c, foot, x + 1, y + h - 17);
            Place(c, LabelText("●  Ready.", 7.5, "MutedTextBrush", false), x + 10, y + h - 15);
            string[] footBtns = { "About", "Help", "Settings" };
            for (int i = 0; i < footBtns.Length; i++)
            {
                Border fb = Field(46, 12);
                fb.Child = LabelText(footBtns[i], 7, "TextBrush", false);
                Place(c, fb, x + w - 158 + i * 50, y + h - 15);
            }
        }

        static void Place(Canvas c, UIElement el, double x, double y)
        {
            Canvas.SetLeft(el, x);
            Canvas.SetTop(el, y);
            c.Children.Add(el);
        }

        static TextBlock LabelText(string text, double size, string brush, bool bold)
        {
            TextBlock t = new TextBlock { Text = text, FontSize = size, FontFamily = new FontFamily("Segoe UI") };
            if (bold) t.FontWeight = FontWeights.SemiBold;
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }

        Border Field(double w, double h)
        {
            Border b = new Border
            {
                Width = w,
                Height = h,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                Padding = new Thickness(4, 0, 3, 0),
                SnapsToDevicePixels = true
            };
            b.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            return b;
        }

        void AddButton(Canvas c, double x, double y, double w, double h, string text, Color fill)
        {
            Border b = new Border
            {
                Width = w,
                Height = h,
                Background = new SolidColorBrush(fill),
                CornerRadius = new CornerRadius(0)
            };
            TextBlock t = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            b.Child = t;
            Canvas.SetLeft(b, x);
            Canvas.SetTop(b, y);
            c.Children.Add(b);
        }

        void DrawBranches(Canvas c)
        {
            double[] cx = { 118, 330, 542 };
            double stemTop = 322;
            double busY = 344;
            Line(c, 330, stemTop, 330, busY);
            Line(c, cx[0], busY, cx[2], busY);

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
                Line(c, cx[i], busY, cx[i], 360);
                Chip(c, cx[i], 360, laptop[i], true);
                double chipBottom = 386;
                if (equip[i].Length == 1)
                {
                    Line(c, cx[i], chipBottom, cx[i], 414);
                    Icon(c, cx[i], 414, kinds[i][0]);
                    Label(c, cx[i], 462, equip[i][0]);
                    NameLabel(c, cx[i], 488, names[i][0]);
                }
                else
                {
                    double left = cx[i] - 58;
                    double right = cx[i] + 58;
                    Line(c, cx[i], chipBottom, cx[i], 400);
                    Line(c, left, 400, right, 400);
                    Line(c, left, 400, left, 414);
                    Line(c, right, 400, right, 414);
                    Icon(c, left, 414, kinds[i][0]);
                    Icon(c, right, 414, kinds[i][1]);
                    Label(c, left, 462, equip[i][0]);
                    Label(c, right, 462, equip[i][1]);
                    NameLabel(c, left, 488, names[i][0]);
                    NameLabel(c, right, 488, names[i][1]);
                }
            }
        }

        void DrawLegend(Canvas c)
        {
            double y = 52;
            ChipAt(c, 8, y, 22, 16, true);
            TextBlock a = new TextBlock { Text = "Your laptop's address", FontSize = 12, Width = 150, TextWrapping = TextWrapping.Wrap };
            a.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Canvas.SetLeft(a, 36);
            Canvas.SetTop(a, y - 1);
            c.Children.Add(a);

            ChipAt(c, 8, y + 40, 22, 16, false);
            TextBlock b = new TextBlock { Text = "Equipment address", FontSize = 12, Width = 150, TextWrapping = TextWrapping.Wrap };
            b.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Canvas.SetLeft(b, 36);
            Canvas.SetTop(b, y + 39);
            c.Children.Add(b);
        }

        void Chip(Canvas c, double cx, double top, string text, bool laptop)
        {
            double w = 124, h = 26;
            Border b = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(laptop ? 0 : 1.25),
                SnapsToDevicePixels = true
            };
            if (laptop)
                b.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            else
            {
                b.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
                b.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            }
            TextBlock t = Mono(text, 12, laptop ? null : "AccentTextBrush");
            if (laptop) t.Foreground = Brushes.White;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            Canvas.SetLeft(b, cx - w / 2);
            Canvas.SetTop(b, top);
            c.Children.Add(b);
        }

        void ChipAt(Canvas c, double x, double y, double w, double h, bool laptop)
        {
            Border b = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(2),
                BorderThickness = new Thickness(laptop ? 0 : 1.25)
            };
            if (laptop) b.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            else
            {
                b.Background = Brushes.Transparent;
                b.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            }
            Canvas.SetLeft(b, x);
            Canvas.SetTop(b, y);
            c.Children.Add(b);
        }

        void Label(Canvas c, double cx, double top, string text)
        {
            Border b = new Border
            {
                Width = 102,
                Height = 22,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1.25),
                SnapsToDevicePixels = true
            };
            b.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            b.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            AutomationProperties.SetAutomationId(b, "Help.WhatDeviceIp");
            TextBlock t = Mono(text, 12, "AccentTextBrush");
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            Canvas.SetLeft(b, cx - 51);
            Canvas.SetTop(b, top);
            c.Children.Add(b);
        }

        void NameLabel(Canvas c, double cx, double top, string text)
        {
            TextBlock t = new TextBlock
            {
                Text = text,
                FontSize = 10.5,
                Width = 114,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap
            };
            t.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            AutomationProperties.SetAutomationId(t, "Help.WhatDeviceName");
            Canvas.SetLeft(t, cx - 57);
            Canvas.SetTop(t, top);
            c.Children.Add(t);
        }

        void Icon(Canvas c, double cx, double top, string kind)
        {
            Canvas g = new Canvas { Width = 32, Height = 30, LayoutTransform = new ScaleTransform(1.4, 1.4) };
            Brush stroke = null;
            Path p = new Path
            {
                StrokeThickness = 1.4,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Fill = Brushes.Transparent
            };
            p.SetResourceReference(Shape.StrokeProperty, "AccentTextBrush");
            stroke = p.Stroke;
            if (kind == "radio")
            {
                p.Data = Geometry.Parse("M 5,13 L 27,13 L 27,28 L 5,28 Z M 16,13 L 16,3 M 16,3 L 12,7 M 16,3 L 20,7 M 9,18 L 15,18 L 15,24 L 9,24 Z M 19,18 L 23,18 M 19,22 L 23,22 M 19,26 L 23,26");
            }
            else if (kind == "switch")
            {
                p.Data = Geometry.Parse("M 2,9 L 30,9 L 30,25 L 2,25 Z M 5,13 L 9,13 L 9,17 L 5,17 Z M 11,13 L 15,13 L 15,17 L 11,17 Z M 17,13 L 21,13 L 21,17 L 17,17 Z M 23,13 L 27,13 L 27,17 L 23,17 Z M 6,21 L 8,21 M 12,21 L 14,21 M 18,21 L 20,21 M 24,21 L 26,21");
            }
            else if (kind == "xing")
            {
                p.Data = Geometry.Parse("M 16,29 L 16,12 M 6,4 L 26,16 M 26,4 L 6,16 M 10,29 L 22,29");
            }
            else if (kind == "panel")
            {
                p.Data = Geometry.Parse("M 3,4 L 29,4 L 29,27 L 3,27 Z M 7,8 L 20,8 L 20,18 L 7,18 Z M 23,9 L 26,9 M 23,13 L 26,13 M 23,17 L 26,17 M 8,22 L 12,22 M 15,22 L 19,22");
            }
            else if (kind == "vfd")
            {
                p.Data = Geometry.Parse("M 6,3 L 26,3 L 26,28 L 6,28 Z M 10,7 L 22,7 L 22,13 L 10,13 Z M 16,21 A 4,4 0 1 1 15.9,21 M 16,21 L 19,18");
            }
            else if (kind == "plc")
            {
                p.Data = Geometry.Parse("M 8,6 L 24,6 L 24,26 L 8,26 Z M 8,6 L 8,3 L 11,3 L 11,6 M 14,6 L 14,3 L 17,3 L 17,6 M 20,6 L 20,3 L 23,3 L 23,6 M 11,11 L 21,11 L 21,18 L 11,18 Z M 9,26 L 9,29 L 12,29 L 12,26 M 15,26 L 15,29 L 18,29 L 18,26 M 21,26 L 21,29");
            }
            else if (kind == "rack")
            {
                p.Data = Geometry.Parse("M 4,2 L 28,2 L 28,29 L 4,29 Z M 4,11 L 28,11 M 4,20 L 28,20 M 8,6 L 18,6 M 8,15 L 18,15 M 8,24 L 18,24 M 22,6 L 24,6 M 22,15 L 24,15 M 22,24 L 24,24");
            }
            else
            {
                p.Data = Geometry.Parse("M 3,5 L 29,5 L 29,27 L 3,27 Z M 7,9 L 25,9 L 25,16 L 7,16 Z M 8,21 A 2.2,2.2 0 1 1 7.9,21 M 15,21 A 2.2,2.2 0 1 1 14.9,21 M 22,21 A 2.2,2.2 0 1 1 21.9,21");
            }
            g.Children.Add(p);
            Canvas.SetLeft(g, cx - 22.4);
            Canvas.SetTop(g, top);
            c.Children.Add(g);
        }

        void Line(Canvas c, double x1, double y1, double x2, double y2)
        {
            Line ln = new Line
            {
                X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
                StrokeThickness = 1.6,
                SnapsToDevicePixels = true
            };
            ln.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
            c.Children.Add(ln);
        }

        static TextBlock Mono(string text, double size, string brushKey)
        {
            TextBlock t = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Consolas"),
                FontSize = size
            };
            if (brushKey != null) t.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return t;
        }
    }
}
