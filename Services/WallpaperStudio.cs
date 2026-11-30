using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace GameBoost.Services;

public static class WallpaperStudio
{
    public static ImageSource Create(string? id, Color accent, Color ink)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brush(ink, 1), null, new System.Windows.Rect(0, 0, 1600, 900));
            if (id == "mesh")
            {
                DrawMesh(dc, accent);
            }
            else if (id == "rings")
            {
                DrawRings(dc, accent);
            }
            else
            {
                DrawNebula(dc, accent);
            }
        }

        return Raster(visual, 1600, 900);
    }

    public static ImageSource LoadFile(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static void DrawNebula(DrawingContext dc, Color accent)
    {
        dc.DrawEllipse(Brush(accent, 0.45), null, new System.Windows.Point(1180, 160), 420, 320);
        dc.DrawEllipse(Brush(accent, 0.22), null, new System.Windows.Point(280, 700), 360, 260);
        dc.DrawEllipse(Brush(Colors.White, 0.08), null, new System.Windows.Point(860, 520), 180, 140);
        dc.DrawEllipse(Brush(accent, 0.16), null, new System.Windows.Point(520, 180), 140, 140);
    }

    private static void DrawMesh(DrawingContext dc, Color accent)
    {
        var pen = new Pen(Brush(accent, 0.28), 1);
        pen.Freeze();
        for (var x = 0; x <= 1600; x += 56)
        {
            dc.DrawLine(pen, new System.Windows.Point(x, 0), new System.Windows.Point(x, 900));
        }

        for (var y = 0; y <= 900; y += 56)
        {
            dc.DrawLine(pen, new System.Windows.Point(0, y), new System.Windows.Point(1600, y));
        }

        dc.DrawEllipse(Brush(accent, 0.3), null, new System.Windows.Point(1100, 240), 220, 220);
    }

    private static void DrawRings(DrawingContext dc, Color accent)
    {
        var pen = new Pen(Brush(accent, 0.55), 8);
        pen.Freeze();
        var faint = new Pen(Brush(accent, 0.2), 2);
        faint.Freeze();
        var center = new System.Windows.Point(1120, 280);
        for (var radius = 80; radius <= 460; radius += 70)
        {
            dc.DrawEllipse(null, radius % 140 == 0 ? pen : faint, center, radius, radius * 0.72);
        }

        dc.DrawEllipse(Brush(accent, 0.2), null, new System.Windows.Point(260, 680), 200, 200);
    }

    private static SolidColorBrush Brush(Color color, double opacity)
    {
        var brush = new SolidColorBrush(color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    private static ImageSource Raster(DrawingVisual visual, int width, int height)
    {
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
