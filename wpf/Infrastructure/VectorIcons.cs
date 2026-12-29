using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace IPbind.Wpf.Infrastructure
{
    /// <summary>
    /// Pure vector (StreamGeometry/Path) icon factory on a 24x24 viewbox.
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
            GatewayRoute
        }

        public static UIElement Create(Kind kind, double size, Brush strokeBrush)
        {
            Canvas c = new Canvas { Width = 24, Height = 24 };
            switch (kind)
            {
                case Kind.CheckCircle:
                    c.Children.Add(MakePath("M 12,3 A 9,9 0 1 1 11.99,3 Z", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 8.5,12.5 L 11,15 L 15.5,9.5", strokeBrush, 1.7));
                    break;
                case Kind.AlertTriangle:
                    c.Children.Add(MakePath("M 12,3 L 21,19.5 L 3,19.5 Z", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 12,9.5 L 12,13.5", strokeBrush, 1.7));
                    c.Children.Add(MakePath("M 12,16.5 L 12.01,16.5", strokeBrush, 1.9));
                    break;
                case Kind.Eye:
                    c.Children.Add(MakePath("M 2,12 C 4.5,7.5 8,5.5 12,5.5 C 16,5.5 19.5,7.5 22,12 C 19.5,16.5 16,18.5 12,18.5 C 8,18.5 4.5,16.5 2,12 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 12,9 A 3,3 0 1 1 11.99,9 Z", strokeBrush, 1.5));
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
                    c.Children.Add(MakePath("M 12,3 A 9,9 0 1 1 11.99,3 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 12,11 L 12,17", strokeBrush, 1.6));
                    c.Children.Add(MakePath("M 12,7.5 L 12.01,7.5", strokeBrush, 1.8));
                    break;
                case Kind.Settings:
                    c.Children.Add(MakePath("M 4,7 L 14,7 M 18,7 L 20,7 M 4,17 L 6,17 M 10,17 L 20,17", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 16,5 A 2,2 0 1 1 15.99,5 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 8,15 A 2,2 0 1 1 7.99,15 Z", strokeBrush, 1.5));
                    break;
                case Kind.GatewayRoute:
                    c.Children.Add(MakePath("M 6,6 A 2,2 0 1 1 5.99,6 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 18,16 A 2,2 0 1 1 17.99,16 Z", strokeBrush, 1.5));
                    c.Children.Add(MakePath("M 8,8 L 13,8 C 14.5,8 15,9 15,10.5 L 15,13.5 C 15,15 15.5,16 16,16", strokeBrush, 1.5));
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

        public static UIElement CreateDynamic(Kind kind, double size, string brushResourceKey)
        {
            Viewbox vb = (Viewbox)Create(kind, size, Brushes.White);
            Canvas c = (Canvas)vb.Child;
            foreach (UIElement el in c.Children)
            {
                Path p = el as Path;
                if (p != null) p.SetResourceReference(Shape.StrokeProperty, brushResourceKey);
            }
            return vb;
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
