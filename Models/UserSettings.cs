namespace GameBoost.Models;

public sealed class UserSettings
{
    public string? GamePath { get; set; }
    public List<string> QuietNames { get; set; } = [];
    public string ThemeId { get; set; } = "violet";
    public string DesignId { get; set; } = "hole";
    public string WallpaperId { get; set; } = "nebula";
    public string? WallpaperPath { get; set; }
    public string SoundId { get; set; } = "click";
    public string IconFrame { get; set; } = "round";
    public string EmblemId { get; set; } = "prism";
    public bool ApplyPowerPlan { get; set; } = true;
    public bool CloseMarked { get; set; } = true;
    public bool RestoreOnExit { get; set; } = true;
    public bool RustProfile { get; set; } = true;
    public bool SessionExtras { get; set; } = true;
    public string? GeminiKey { get; set; }
    public string Priority { get; set; } = "high";
}
