using System.Windows;
using System.Windows.Media;
using MaterialDesignThemes.Wpf;

namespace GameBoost.Services;

public sealed record ThemePalette(
    string Id,
    string Title,
    Color Window,
    Color Panel,
    Color Rail,
    Color Accent,
    Color Text,
    Color Muted,
    Color Line,
    Color Danger,
    Color AccentSoft);

public static class ThemeCatalog
{
    private static readonly ThemePalette[] All =
    [
        new("violet", "Фиолет",
            Rgb(0x14, 0x0A, 0x22), Argb(0xD8, 0x28, 0x16, 0x42), Rgb(0x1A, 0x0C, 0x2E),
            Rgb(0xE8, 0x79, 0xF9), Rgb(0xF8, 0xF4, 0xFF), Rgb(0xC4, 0xB4, 0xDE),
            Rgb(0x6A, 0x48, 0x88), Rgb(0xFF, 0x5A, 0x7A), Argb(0x55, 0xE8, 0x79, 0xF9)),
        new("field", "Поле",
            Rgb(0x12, 0x18, 0x0E), Argb(0xD8, 0x1A, 0x22, 0x14), Rgb(0x14, 0x1C, 0x10),
            Rgb(0xD6, 0xFF, 0x4A), Rgb(0xF4, 0xF7, 0xEC), Rgb(0x9A, 0xA5, 0x8A),
            Rgb(0x3A, 0x4A, 0x28), Rgb(0xFF, 0x5A, 0x36), Argb(0x55, 0xD6, 0xFF, 0x4A)),
        new("ice", "Лёд",
            Rgb(0x07, 0x14, 0x1E), Argb(0xD8, 0x10, 0x24, 0x33), Rgb(0x0A, 0x18, 0x24),
            Rgb(0x67, 0xE8, 0xF9), Rgb(0xE8, 0xF7, 0xFF), Rgb(0x8A, 0xA8, 0xB8),
            Rgb(0x2A, 0x4A, 0x5C), Rgb(0xFF, 0x6B, 0x6B), Argb(0x55, 0x67, 0xE8, 0xF9)),
        new("ember", "Жар",
            Rgb(0x16, 0x0A, 0x08), Argb(0xD8, 0x2A, 0x14, 0x10), Rgb(0x1C, 0x0E, 0x0C),
            Rgb(0xFF, 0x7A, 0x45), Rgb(0xFF, 0xF4, 0xEE), Rgb(0xC8, 0xA4, 0x98),
            Rgb(0x5C, 0x32, 0x24), Rgb(0xFF, 0xD6, 0x4A), Argb(0x55, 0xFF, 0x7A, 0x45)),
        new("ink", "Чернила",
            Rgb(0x08, 0x08, 0x08), Argb(0xC8, 0x12, 0x12, 0x12), Rgb(0x0C, 0x0C, 0x0C),
            Rgb(0xFF, 0xFF, 0xFF), Rgb(0xF5, 0xF5, 0xF5), Rgb(0xB5, 0xB5, 0xB5),
            Rgb(0xE6, 0xE6, 0xE6), Rgb(0xFF, 0xFF, 0xFF), Argb(0x66, 0xFF, 0xFF, 0xFF))
    ];

    public static ThemePalette Find(string? id) =>
        All.FirstOrDefault(theme => theme.Id == id) ?? All[0];

    public static void Apply(ThemePalette theme)
    {
        var resources = Application.Current.Resources;
        Set(resources, "Ink", theme.Window);
        Set(resources, "Panel", theme.Panel);
        Set(resources, "Rail", theme.Rail);
        Set(resources, "Accent", theme.Accent);
        Set(resources, "Paper", theme.Text);
        Set(resources, "Moss", theme.Muted);
        Set(resources, "Line", theme.Line);
        Set(resources, "Ember", theme.Danger);
        Set(resources, "AccentSoft", theme.AccentSoft);
        try
        {
            var helper = new PaletteHelper();
            var material = helper.GetTheme();
            material.SetBaseTheme(BaseTheme.Dark);
            material.SetPrimaryColor(theme.Accent);
            material.SetSecondaryColor(theme.Accent);
            helper.SetTheme(material);
        }
        catch
        {
            // Кнопки Material остаются на тёмной теме, если палитра ещё не собрана.
        }
    }

    private static void Set(ResourceDictionary resources, string key, Color color)
    {
        if (resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    private static Color Argb(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
}
