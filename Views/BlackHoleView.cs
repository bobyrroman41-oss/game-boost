using System.Windows;
using System.Windows.Media;

namespace GameBoost.Views;

public sealed class BlackHoleView : FrameworkElement
{
    private readonly (double X, double Y, double Size, double Phase)[] _stars;
    private bool _hooked;
    private TimeSpan _last;

    public BlackHoleView()
    {
        IsHitTestVisible = false;
        var random = new Random(11);
        _stars = Enumerable.Range(0, 180)
            .Select(_ => (random.NextDouble(), random.NextDouble(), 0.6 + random.NextDouble() * 1.6, random.NextDouble() * Math.PI * 2))
            .ToArray();
        Loaded += (_, _) => Hook();
        Unloaded += (_, _) => Unhook();
    }

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (VisualParent is null)
        {
            Unhook();
        }
        else
        {
            Hook();
        }
    }

    private void Hook()
    {
        if (_hooked)
        {
            return;
        }

        _hooked = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Unhook()
    {
        if (!_hooked)
        {
            return;
        }

        _hooked = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!IsVisible || e is not RenderingEventArgs args || args.RenderingTime == _last)
        {
            return;
        }

        _last = args.RenderingTime;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext context)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width < 10 || height < 10)
        {
            return;
        }

        var accent = ResourceColor("Accent", Colors.White);
        var ink = ResourceColor("Ink", Color.FromRgb(8, 8, 8));
        context.DrawRectangle(new SolidColorBrush(ink), null, new Rect(0, 0, width, height));
        var time = _last.TotalSeconds;
        foreach (var star in _stars)
        {
            var twinkle = 0.35 + 0.65 * (0.5 + 0.5 * Math.Sin(time * 1.4 + star.Phase));
            var brush = new SolidColorBrush(Color.FromArgb((byte)(40 + 180 * twinkle), 255, 255, 255));
            context.DrawEllipse(brush, null, new Point(star.X * width, star.Y * height), star.Size, star.Size);
        }

        var center = new Point(width * 0.5, height * 0.46);
        var radius = Math.Min(width, height) * 0.34;
        var spin = time * 0.55;
        for (var ring = 4; ring >= 1; ring--)
        {
            var scale = 0.55 + ring * 0.18;
            for (var step = 0; step < 220; step++)
            {
                var angle = step / 220d * Math.PI * 2 + spin * (ring % 2 == 0 ? 1 : -0.6);
                var depth = 0.5 + 0.5 * Math.Sin(angle);
                var x = Math.Cos(angle) * radius * scale;
                var y = Math.Sin(angle) * radius * scale * 0.28;
                var hot = Math.Pow(Math.Clamp(0.5 + 0.5 * Math.Cos(angle - spin), 0, 1), 1.4);
                var alpha = (byte)(18 + 150 * hot * (0.45 + depth));
                var dot = new SolidColorBrush(Color.FromArgb(alpha, Mix(accent.R, hot), Mix(accent.G, hot), Mix(accent.B, hot)));
                var size = 1.1 + hot * 2.2;
                context.DrawEllipse(dot, null, new Point(center.X + x, center.Y + y), size, size);
            }
        }

        var shadow = radius * 0.34;
        context.DrawEllipse(Brushes.Black, new Pen(new SolidColorBrush(accent), 2.2), center, shadow, shadow * 0.92);
        context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(180, accent.R, accent.G, accent.B)), 6), center, shadow * 1.18, shadow * 1.05);
    }

    private static Color ResourceColor(string key, Color fallback)
    {
        return Application.Current?.Resources[key] is SolidColorBrush brush ? brush.Color : fallback;
    }

    private static byte Mix(byte channel, double hot) => (byte)(channel * (0.45 + 0.55 * hot));
}
