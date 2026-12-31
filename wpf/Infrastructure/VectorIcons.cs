using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace IPbind.Wpf.Infrastructure
{
    /// <summary>
    /// Pure vector (StreamGeometry/Path/Ellipse) icon factory on a 24x24 viewbox.
    /// Zero raster bitmaps so every icon stays razor-sharp at 100-225% DPI.
    /// </summary>
    public static class VectorIcons
    {
        public enum Kind
        {
            CheckCircle,
            AlertTriangle,
            Eye,
            Refresh,
            Terminal,
            Play,
            Undo,
            InfoCircle,
            Settings,
            GatewayRoute,
            LinkChain,
            Book,
            Download,
            Folder,
            Shield,
            Devices,
            NoInternet
        }

        public static UIElement Create(Kind kind, double size, Brush strokeBrush)
        {
            Canvas c = new Canvas { Width = 24, Height = 24 };
            switch (kind)
            {
                case Kind.CheckCircle:
                    c.Children.Add(MakeCircle(12, 12, 9, strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 8.5,12.5 L 11,15 L 15.5,9.5", strokeBrush, 1.7));
                    break;
                case Kind.AlertTriangle:
                    c.Children.Add(MakePath("M 12,3 L 21,19.5 L 3,19.5 Z", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 12,9.5 L 12,13.5", strokeBrush, 1.7));
                    c.Children.Add(MakePath("M 12,16.5 L 12.01,16.5", strokeBrush, 1.9));
                    break;
                case Kind.Eye:
                    c.Children.Add(MakePath("M 2,12 C 4.5,7.5 8,5.5 12,5.5 C 16,5.5 19.5,7.5 22,12 C 19.5,16.5 16,18.5 12,18.5 C 8,18.5 4.5,16.5 2,12 Z", strokeBrush, 1.5));
                    c.Children.Add(MakeCircle(12, 12, 3, strokeBrush, 1.5));
                    break;
                case Kind.Refresh:
                    c.Children.Add(MakePath("M 20,12 A 8,8 0 1 1 17.6,6.3", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 20,4 L 20,9 L 15,9", strokeBrush, 1.6));
                    break;
                case Kind.Terminal:
                    c.Children.Add(MakePath("M 3,5 L 21,5 L 21,19 L 3,19 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 7,10 L 10,12.5 L 7,15", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 12,15 L 17,15", strokeBrush, 1.5));
                    break;
                case Kind.Play:
                    c.Children.Add(MakePath("M 7,5 L 19,12 L 7,19 Z", strokeBrush, 1.6));
                    break;
                case Kind.Undo:
                    c.Children.Add(MakePath("M 9,7 L 4,11 L 9,15", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 4,11 L 14,11 C 17.3,11 20,13.5 20,16.5 C 20,18.2 18.8,19.5 17,19.5 L 13,19.5", strokeBrush, 1.6));
                    break;
                case Kind.InfoCircle:
                    c.Children.Add(MakeCircle(12, 12, 9, strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 12,11 L 12,17", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 12,7.5 L 12.01,7.5", strokeBrush, 1.8));
                    break;
                case Kind.Settings:
                    c.Children.Add(MakePath("M 4,7 L 14,7 M 18,7 L 20,7 M 4,17 L 6,17 M 10,17 L 20,17", strokeBrush, 1.5));
                    c.Children.Add(MakeCircle(16, 7, 2, strokeBrush, 1.5));
                    c.Children.Add(MakeCircle(8, 17, 2, strokeBrush, 1.5));
                    break;
                case Kind.GatewayRoute:
                    // Exact route-link glyph from C-dark.html
                    c.Children.Add(MakeCircle(6, 6, 2.5, strokeBrush, 1.5));
                    c.Children.Add(MakeCircle(18, 18, 2.5, strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 8.5,6 L 15,6 A 3,3 0 0 1 15,12 L 9,12 A 3,3 0 0 0 9,18 L 15.5,18", strokeBrush, 1.5));
                    break;
                case Kind.LinkChain:
                    c.Children.Add(MakePath("M 10,13 A 5,5 0 0 0 17.5,13.5 L 20,11 A 5,5 0 0 0 13,4 L 11.5,5.5", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 14,11 A 5,5 0 0 0 6.5,10.5 L 4,13 A 5,5 0 0 0 11,20 L 12.5,18.5", strokeBrush, 1.6));
                    break;
                case Kind.Book:
                    c.Children.Add(MakePath("M 4,5.5 C 4,4.5 5,4 6.5,4 L 11,4 C 11.6,4 12,4.4 12,5 L 12,20 C 12,19 11,18.5 9.5,18.5 L 4,18.5 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 20,5.5 C 20,4.5 19,4 17.5,4 L 13,4 C 12.4,4 12,4.4 12,5 L 12,20 C 12,19 13,18.5 14.5,18.5 L 20,18.5 Z", strokeBrush, 1.5));
                    break;
                case Kind.Download:
                    c.Children.Add(MakePath("M 12,4 L 12,15", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 7.5,10.5 L 12,15 L 16.5,10.5", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 4,19 L 20,19", strokeBrush, 1.6));
                    break;
                case Kind.Folder:
                    c.Children.Add(MakePath("M 3,6.5 C 3,5.7 3.7,5 4.5,5 L 9.5,5 L 11.5,7.5 L 19.5,7.5 C 20.3,7.5 21,8.2 21,9 L 21,18 C 21,18.8 20.3,19.5 19.5,19.5 L 4.5,19.5 C 3.7,19.5 3,18.8 3,18 Z", strokeBrush, 1.5));
                    break;
                case Kind.Shield:
                    c.Children.Add(MakePath("M 12,3 L 19,6 L 19,12 C 19,16.5 15.8,19.8 12,21 C 8.2,19.8 5,16.5 5,12 L 5,6 Z", strokeBrush, 1.5));
                    break;
                case Kind.Devices:
                    c.Children.Add(MakePath("M 3,6 L 16,6 L 16,15 L 3,15 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 6,18 L 13,18 M 9.5,15 L 9.5,18", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 17,10 L 21,10 L 21,19 L 17,19 Z", strokeBrush, 1.5));
                    break;
                case Kind.NoInternet:
                    c.Children.Add(MakeCircle(12, 12, 9, strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 5.6,5.6 L 18.4,18.4", strokeBrush, 1.6));
                    break;
            }
            return new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                Child = c,
                SnapsToDevicePixels = false
            };
        }

        // Exact port of prod 2.3.166 DhcpReminderForm.VectorIcon row glyphs (22x22).
        public static UIElement CreateReminderRowIcon(Kind kind, double size)
        {
            Canvas c = new Canvas { Width = 22, Height = 22 };
            switch (kind)
            {
                case Kind.NoInternet:
                    Path globe = new Path { Data = new EllipseGeometry(new Point(11, 11), 8, 8), StrokeThickness = 1.6 };
                    globe.SetResourceReference(Shape.StrokeProperty, "DialogAmberBrush");
                    c.Children.Add(globe);
                    AddReminderStroke(c, "M3,11 L19,11 M11,3 C13.6,5.4 13.6,16.6 11,19 M11,3 C8.4,5.4 8.4,16.6 11,19", 1.6, "DialogAmberBrush");
                    AddReminderStroke(c, "M4,4 L18,18", 4, "WarningIconCutoutBrush");
                    AddReminderStroke(c, "M4,4 L18,18", 1.6, "DialogAmberBrush");
                    break;
                case Kind.Devices:
                    AddReminderRect(c, 2.5, 4, 7, 6);
                    AddReminderRect(c, 12.5, 4, 7, 6);
                    AddReminderStroke(c, "M6,10 L6,14 L16,14 L16,10 M11,14 L11,18 M8,18 L14,18", 1.6, "DialogAmberBrush");
                    break;
                case Kind.Shield:
                    AddReminderStroke(c, "M11,2.5 L18,5 L18,10 C18,14.2 15.1,17.4 11,19 C6.9,17.4 4,14.2 4,10 L4,5 Z", 1.6, "DialogAmberBrush");
                    AddReminderStroke(c, "M11,7.5 L11,12 M11,15 L11,15.2", 1.6, "DialogAmberBrush");
                    break;
            }
            return new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, Child = c, SnapsToDevicePixels = false };
        }

        static void AddReminderStroke(Canvas c, string data, double thickness, string brush)
        {
            Path path = MakePath(data, null, thickness);
            path.SetResourceReference(Shape.StrokeProperty, brush);
            c.Children.Add(path);
        }

        static void AddReminderRect(Canvas c, double x, double y, double w, double h)
        {
            // Path strokes are centered on the geometry, as in prod WinForms.
            Path rect = new Path
            {
                Data = new RectangleGeometry(new Rect(x, y, w, h), 1, 1),
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round
            };
            rect.SetResourceReference(Shape.StrokeProperty, "DialogAmberBrush");
            c.Children.Add(rect);
        }

        public static UIElement CreateFilledWarning(double size)
        {
            return CreateFilledWarning(size, null);
        }

        public static UIElement CreateFilledWarning(double size, Brush ink)
        {
            Canvas c = new Canvas { Width = 36, Height = 36 };
            System.Windows.Shapes.Path tri = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M18,4.5 L33,31 L3,31 Z"),
                StrokeThickness = 3,
                StrokeLineJoin = PenLineJoin.Round
            };
            tri.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "DialogAmberBrush");
            tri.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "DialogAmberBrush");
            c.Children.Add(tri);
            System.Windows.Shapes.Path stem = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M18,14 L18,22"),
                StrokeThickness = 3,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            if (ink != null) stem.Stroke = ink; else stem.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "DialogWarningInkBrush");
            c.Children.Add(stem);
            Ellipse dot = new Ellipse { Width = 3.6, Height = 3.6 };
            if (ink != null) dot.Fill = ink; else dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "DialogWarningInkBrush");
            Canvas.SetLeft(dot, 16.2);
            Canvas.SetTop(dot, 24.7);
            c.Children.Add(dot);
            Viewbox vb = new Viewbox { Width = size, Height = size, Child = c, Stretch = Stretch.Uniform };
            return vb;
        }

        public static UIElement CreateDynamic(Kind kind, double size, string brushResourceKey)
        {
            Viewbox vb = (Viewbox)Create(kind, size, Brushes.White);
            Canvas c = (Canvas)vb.Child;
            foreach (UIElement el in c.Children)
            {
                Shape sh = el as Shape;
                if (sh != null) sh.SetResourceReference(Shape.StrokeProperty, brushResourceKey);
            }
            return vb;
        }

        static Ellipse MakeCircle(double cx, double cy, double r, Brush stroke, double thickness)
        {
            Ellipse e = new Ellipse
            {
                Width = r * 2,
                Height = r * 2,
                Stroke = stroke,
                StrokeThickness = thickness,
                Fill = Brushes.Transparent
            };
            Canvas.SetLeft(e, cx - r);
            Canvas.SetTop(e, cy - r);
            return e;
        }

        static Path MakePath(string data, Brush stroke, double thickness)
        {
            Geometry g = Geometry.Parse(data);
            g.Freeze();
            return new Path
            {
                Data = g,
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
        }
    }
}
