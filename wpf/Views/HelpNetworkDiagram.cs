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
        const double DesignH = 316;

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
            DrawLegend(canvas);
            Child = canvas;
        }

        void DrawApp(Canvas c)
        {
            double x = 188, y = 4, w = 284, h = 150;
            Border win = new Border
            {
                Width = w,
                Height = h,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true
            };
            win.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            win.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            Canvas.SetLeft(win, x);
            Canvas.SetTop(win, y);
            c.Children.Add(win);

            Border bar = new Border
            {
                Width = w - 2,
                Height = 26,
                CornerRadius = new CornerRadius(5, 5, 0, 0)
            };
            bar.SetResourceReference(Border.BackgroundProperty, "ChromeBrush");
            Canvas.SetLeft(bar, x + 1);
            Canvas.SetTop(bar, y + 1);
            c.Children.Add(bar);

            TextBlock title = new TextBlock
            {
                Text = "IPbind",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Canvas.SetLeft(title, x + 12);
            Canvas.SetTop(title, y + 6);
            c.Children.Add(title);

            string[] list = { "10.10.10.98/24", "192.168.1.98/24", "192.168.0.98/24" };
            for (int i = 0; i < list.Length; i++)
            {
                TextBlock row = Mono(list[i], 11.5, "TextBrush");
                Canvas.SetLeft(row, x + 14);
                Canvas.SetTop(row, y + 34 + i * 18);
                c.Children.Add(row);
            }

            AddButton(c, x + 14, y + 112, 124, 26, "Apply Static IPs", Color.FromRgb(0x2E, 0x7D, 0x32));
            AddButton(c, x + 146, y + 112, 124, 26, "Return to DHCP", Color.FromRgb(0x19, 0x5A, 0xA0));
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
            double stemTop = 154;
            double busY = 176;
            Line(c, 330, stemTop, 330, busY);
            Line(c, cx[0], busY, cx[2], busY);

            string[] laptop = { "10.10.10.98", "192.168.1.98", "192.168.0.98" };
            string[][] equip = {
                new string[] { "10.10.10.5", "10.10.10.20" },
                new string[] { "192.168.1.10" },
                new string[] { "192.168.0.50", "192.168.0.20" }
            };
            string[][] kinds = {
                new string[] { "controller", "rack" },
                new string[] { "radio" },
                new string[] { "switch", "plc" }
            };

            for (int i = 0; i < 3; i++)
            {
                Line(c, cx[i], busY, cx[i], 192);
                Chip(c, cx[i], 192, laptop[i], true);
                double chipBottom = 218;
                if (equip[i].Length == 1)
                {
                    Line(c, cx[i], chipBottom, cx[i], 246);
                    Icon(c, cx[i], 246, kinds[i][0]);
                    Label(c, cx[i], 282, equip[i][0]);
                }
                else
                {
                    double left = cx[i] - 58;
                    double right = cx[i] + 58;
                    Line(c, cx[i], chipBottom, cx[i], 232);
                    Line(c, left, 232, right, 232);
                    Line(c, left, 232, left, 246);
                    Line(c, right, 232, right, 246);
                    Icon(c, left, 246, kinds[i][0]);
                    Icon(c, right, 246, kinds[i][1]);
                    Label(c, left, 282, equip[i][0]);
                    Label(c, right, 282, equip[i][1]);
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
            TextBlock t = Mono(text, 12, "AccentTextBrush");
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            Canvas.SetLeft(b, cx - 51);
            Canvas.SetTop(b, top);
            c.Children.Add(b);
        }

        void Icon(Canvas c, double cx, double top, string kind)
        {
            Canvas g = new Canvas { Width = 32, Height = 30 };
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
                p.Data = Geometry.Parse("M 6,14 L 26,14 L 26,28 L 6,28 Z M 16,14 L 16,6 M 11,4 L 16,6 L 21,4 M 10,21 L 14,21 M 18,21 L 22,21");
            }
            else if (kind == "switch")
            {
                p.Data = Geometry.Parse("M 3,10 L 29,10 L 29,24 L 3,24 Z M 7,15 L 11,15 L 11,19 L 7,19 Z M 14,15 L 18,15 L 18,19 L 14,19 Z M 21,15 L 25,15 L 25,19 L 21,19 Z");
            }
            else if (kind == "plc")
            {
                p.Data = Geometry.Parse("M 7,4 L 25,4 L 25,28 L 7,28 Z M 11,9 L 21,9 M 11,14 L 21,14 M 11,19 L 17,19 M 10,24 L 13,24 M 16,24 L 19,24");
            }
            else if (kind == "rack")
            {
                p.Data = Geometry.Parse("M 5,3 L 27,3 L 27,28 L 5,28 Z M 5,11 L 27,11 M 5,19 L 27,19 M 9,7 L 12,7 M 9,15 L 12,15 M 9,23 L 12,23");
            }
            else
            {
                p.Data = Geometry.Parse("M 4,6 L 28,6 L 28,26 L 4,26 Z M 9,12 A 2,2 0 1 1 8.9,12 M 16,12 A 2,2 0 1 1 15.9,12 M 23,12 A 2,2 0 1 1 22.9,12 M 9,20 L 23,20");
            }
            g.Children.Add(p);
            Canvas.SetLeft(g, cx - 16);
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
