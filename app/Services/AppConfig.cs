using System.Text.Json;
using Microsoft.Win32;

namespace GlyphWallpaper.Services;

/// <summary>
/// 11-bit RemixMask flags:
///   1 (bit 0) = ASCII 3x3 shape-matched
///   2 (bit 1) = HEX color codes (#RRGGBB)
///   4 (bit 2) = Color names (EN)
///   8 (bit 3) = Color names (RU)
///  16 (bit 4) = Dynamic Context Code / Script
///  32 (bit 5) = Custom user words
///  64 (bit 6) = Digits (0-9)
/// 128 (bit 7) = Binary (01)
/// 256 (bit 8) = Matrix Katakana
/// 512 (bit 9) = Cyber / Math glyphs
/// 1024 (bit 10) = Gradient Flow strokes (- / | \ ~ + #)
/// </summary>
public sealed class WallpaperSettings
{
    public string VideoPath { get; set; } = "";
    public string MonitorDeviceName { get; set; } = "";
    public string DisplayMode { get; set; } = "desktop"; // desktop | window
    public bool Autostart { get; set; } = false;
    public bool PauseOnFullscreen { get; set; } = true;

    // Text & Fill modes
    public string TextMode { get; set; } = "shape";
    public int RemixMask { get; set; } = 1 | 2 | 4 | 16;
    public int RemixSlotSize { get; set; } = 8;          // 4, 8, 12, 16
    public string TextAnim { get; set; } = "live_type";  // static, live_type, scroll, rain, pulse
    public double AnimSpeed { get; set; } = 1.0;         // 0.2..3.0
    public string CustomText { get; set; } = "shadow light pulse matrix cyber flow neon drift";

    // Typography
    public string FontFamily { get; set; } = "Consolas"; // Consolas, Courier New, Lucida Console, MS Gothic
    public bool FontBold { get; set; } = true;
    public int FontSize { get; set; } = 13;              // 8..26

    // Color & Detail
    public string Theme { get; set; } = "natural";       // natural (default!), vivid, poster, matrix, cyberpunk, amber, crimson, mono
    public string Fit { get; set; } = "cover";           // cover | contain
    public double CellBg { get; set; } = 0.12;           // 0.0..0.65
    public double BlackCut { get; set; } = 0.04;         // 0.0..0.35
    public double Brightness { get; set; } = 1.0;        // 0.5..1.8
    public double Gamma { get; set; } = 0.96;            // 0.5..1.8
    public double Saturation { get; set; } = 1.10;       // 0.4..2.5
    public double Contrast { get; set; } = 1.08;         // 0.7..1.8
    public double Clarity { get; set; } = 0.75;          // 0.0..1.5
    public double EdgeBoost { get; set; } = 1.55;        // 1.0..2.5
    public double Hysteresis { get; set; } = 0.055;      // 0.0..0.15

    // Effects & HUD
    public double MediaUnderlay { get; set; } = 0.0;     // 0.0..0.85 (soft original photo/video under glyphs)
    public double LightWave { get; set; } = 0.0;         // 0.0..1.0 (radial warm light pulse & shimmer)
    public double Particles { get; set; } = 0.0;         // 0.0..1.0 (floating atmospheric light grains)
    public double Glow { get; set; } = 0.0;              // 0.0..0.5
    public double MatrixRain { get; set; } = 0.0;        // 0.0..1.0
    public double Scanlines { get; set; } = 0.0;         // 0.0..1.0
    public double Chromatic { get; set; } = 0.0;         // 0.0..1.0
    public bool Invert { get; set; } = false;
    public bool FlipH { get; set; } = false;
    public string ShowHud { get; set; } = "none";        // none | corner | bottom

    // Playback
    public double PlaybackSpeed { get; set; } = 1.0;
    public bool Muted { get; set; } = true;
    public int TargetFps { get; set; } = 30;
}

public sealed class SavedPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string TextMode { get; set; } = "shape";
    public int RemixMask { get; set; } = 23;
    public int RemixSlotSize { get; set; } = 8;
    public string TextAnim { get; set; } = "live_type";
    public double AnimSpeed { get; set; } = 1.0;
    public string CustomText { get; set; } = "";
    public string FontFamily { get; set; } = "Consolas";
    public bool FontBold { get; set; } = true;
    public int FontSize { get; set; } = 13;
    public string Theme { get; set; } = "natural";
    public string Fit { get; set; } = "cover";
    public double CellBg { get; set; } = 0.12;
    public double BlackCut { get; set; } = 0.04;
    public double Brightness { get; set; } = 1.0;
    public double Gamma { get; set; } = 0.96;
    public double Saturation { get; set; } = 1.10;
    public double Contrast { get; set; } = 1.08;
    public double Clarity { get; set; } = 0.75;
    public double EdgeBoost { get; set; } = 1.55;
    public double Hysteresis { get; set; } = 0.055;
    public double MediaUnderlay { get; set; } = 0.0;
    public double LightWave { get; set; } = 0.0;
    public double Particles { get; set; } = 0.0;
    public double Glow { get; set; } = 0.0;
    public double MatrixRain { get; set; } = 0.0;
    public double Scanlines { get; set; } = 0.0;
    public double Chromatic { get; set; } = 0.0;
    public bool Invert { get; set; } = false;
    public bool FlipH { get; set; } = false;
    public string ShowHud { get; set; } = "none";
    public double PlaybackSpeed { get; set; } = 1.0;

    public static SavedPreset FromSettings(string id, string name, WallpaperSettings s) => new()
    {
        Id = id, Name = name,
        TextMode = s.TextMode, RemixMask = s.RemixMask, RemixSlotSize = s.RemixSlotSize,
        TextAnim = s.TextAnim, AnimSpeed = s.AnimSpeed, CustomText = s.CustomText,
        FontFamily = s.FontFamily, FontBold = s.FontBold, FontSize = s.FontSize,
        Theme = s.Theme, Fit = s.Fit, CellBg = s.CellBg, BlackCut = s.BlackCut,
        Brightness = s.Brightness, Gamma = s.Gamma, Saturation = s.Saturation, Contrast = s.Contrast,
        Clarity = s.Clarity, EdgeBoost = s.EdgeBoost, Hysteresis = s.Hysteresis,
        MediaUnderlay = s.MediaUnderlay, LightWave = s.LightWave, Particles = s.Particles,
        Glow = s.Glow, MatrixRain = s.MatrixRain, Scanlines = s.Scanlines, Chromatic = s.Chromatic,
        Invert = s.Invert, FlipH = s.FlipH, ShowHud = s.ShowHud, PlaybackSpeed = s.PlaybackSpeed
    };

    public void ApplyTo(WallpaperSettings s)
    {
        s.TextMode = TextMode;
        s.RemixMask = RemixMask > 0 ? RemixMask : 23;
        s.RemixSlotSize = RemixSlotSize > 0 ? RemixSlotSize : 8;
        s.TextAnim = string.IsNullOrWhiteSpace(TextAnim) ? "live_type" : TextAnim;
        s.AnimSpeed = AnimSpeed > 0 ? AnimSpeed : 1.0;
        if (!string.IsNullOrWhiteSpace(CustomText)) s.CustomText = CustomText;
        s.FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? "Consolas" : FontFamily;
        s.FontBold = FontBold;
        s.FontSize = FontSize > 0 ? FontSize : 13;
        s.Theme = string.IsNullOrWhiteSpace(Theme) ? "natural" : Theme;
        s.Fit = string.IsNullOrWhiteSpace(Fit) ? "cover" : Fit;
        s.CellBg = CellBg;
        s.BlackCut = BlackCut;
        s.Brightness = Brightness > 0 ? Brightness : 1.0;
        s.Gamma = Gamma > 0 ? Gamma : 0.96;
        s.Saturation = Saturation;
        s.Contrast = Contrast;
        s.Clarity = Clarity;
        s.EdgeBoost = EdgeBoost;
        s.Hysteresis = Hysteresis;
        s.MediaUnderlay = MediaUnderlay;
        s.LightWave = LightWave;
        s.Particles = Particles;
        s.Glow = Glow;
        s.MatrixRain = MatrixRain;
        s.Scanlines = Scanlines;
        s.Chromatic = Chromatic;
        s.Invert = Invert;
        s.FlipH = FlipH;
        s.ShowHud = string.IsNullOrWhiteSpace(ShowHud) ? "none" : ShowHud;
        s.PlaybackSpeed = PlaybackSpeed > 0 ? PlaybackSpeed : 1.0;
    }
}

public static class ConfigManager
{
    private const string AutostartKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutostartValueName = "GlyphWallpaper";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string AppDataDir
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GlyphWallpaper");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string ConfigFilePath => Path.Combine(AppDataDir, "config.json");
    public static string PresetsFilePath => Path.Combine(AppDataDir, "presets.json");

    public static WallpaperSettings Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var json = File.ReadAllText(ConfigFilePath);
                var cfg = JsonSerializer.Deserialize<WallpaperSettings>(json, JsonOptions);
                if (cfg != null)
                {
                    cfg.Autostart = IsAutostartEnabled();
                    if (cfg.RemixMask <= 0) cfg.RemixMask = 1 | 2 | 4 | 16;
                    if (cfg.RemixSlotSize < 4) cfg.RemixSlotSize = 8;
                    if (string.IsNullOrWhiteSpace(cfg.TextAnim)) cfg.TextAnim = "live_type";
                    if (cfg.AnimSpeed <= 0) cfg.AnimSpeed = 1.0;
                    if (cfg.Brightness <= 0) cfg.Brightness = 1.0;
                    if (cfg.Gamma <= 0) cfg.Gamma = 0.96;
                    if (string.IsNullOrWhiteSpace(cfg.FontFamily)) cfg.FontFamily = "Consolas";
                    if (string.IsNullOrWhiteSpace(cfg.ShowHud)) cfg.ShowHud = "none";
                    return cfg;
                }
            }
        }
        catch { }

        var fresh = new WallpaperSettings();
        fresh.Autostart = IsAutostartEnabled();
        return fresh;
    }

    public static void Save(WallpaperSettings cfg)
    {
        try
        {
            File.WriteAllText(ConfigFilePath, JsonSerializer.Serialize(cfg, JsonOptions));
        }
        catch { }
    }

    public static List<SavedPreset> LoadPresets()
    {
        try
        {
            if (File.Exists(PresetsFilePath))
            {
                var list = JsonSerializer.Deserialize<List<SavedPreset>>(File.ReadAllText(PresetsFilePath), JsonOptions);
                if (list != null) return list;
            }
        }
        catch { }
        return new List<SavedPreset>();
    }

    public static void SavePresets(List<SavedPreset> presets)
    {
        try
        {
            File.WriteAllText(PresetsFilePath, JsonSerializer.Serialize(presets, JsonOptions));
        }
        catch { }
    }

    public static bool IsAutostartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutostartKeyPath, false);
            return key?.GetValue(AutostartValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch { return false; }
    }

    public static void SetAutostart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AutostartKeyPath, true);
            if (key == null) return;
            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                    key.SetValue(AutostartValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(AutostartValueName, false);
            }
        }
        catch { }
    }
}
