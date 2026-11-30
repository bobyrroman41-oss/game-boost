using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameBoost.Services;

public static class EmblemFactory
{
    public static ImageSource Create(string? id, Color accent)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var brush = new SolidColorBrush(accent);
            brush.Freeze();
            var pen = new Pen(brush, 3);
            pen.Freeze();
            switch (id)
            {
                case "bolt":
                    dc.DrawGeometry(brush, null, Figure(true,
                        new Point(38, 4), new Point(14, 34), new Point(28, 34), new Point(22, 60), new Point(50, 26), new Point(34, 26)));
                    break;
                case "ring":
                    dc.DrawEllipse(null, pen, new Point(32, 32), 22, 22);
                    dc.DrawEllipse(brush, null, new Point(32, 32), 6, 6);
                    break;
                case "glyph":
                    dc.DrawRoundedRectangle(null, pen, new Rect(10, 10, 44, 44), 10, 10);
                    dc.DrawLine(pen, new Point(20, 42), new Point(44, 20));
                    dc.DrawEllipse(brush, null, new Point(24, 24), 3, 3);
                    break;
                default:
                    dc.DrawGeometry(null, pen, Figure(true,
                        new Point(32, 6), new Point(54, 32), new Point(32, 58), new Point(10, 32)));
                    dc.DrawLine(pen, new Point(10, 32), new Point(54, 32));
                    break;
            }
        }

        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    public static ImageSource ToWindowIcon(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    private static StreamGeometry Figure(bool filled, params Point[] points)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(points[0], filled, true);
            ctx.PolyLineTo(points.Skip(1).ToArray(), true, true);
        }

        geometry.Freeze();
        return geometry;
    }
}
