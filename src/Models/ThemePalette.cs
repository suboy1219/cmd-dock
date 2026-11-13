using System.Windows.Media;

namespace CmdDock.Models;

public sealed class ThemePalette
{
    public string Key { get; init; } = "dark";
    public bool IsLight { get; init; }
    public Color Background { get; init; }
    public Color Foreground { get; init; }
    public Color BrightForeground { get; init; }
    public Color Panel { get; init; }
    public Color PanelHover { get; init; }
    public Color Border { get; init; }
    public Color Accent { get; init; }
    public Color Muted { get; init; }
    public Color Selection { get; init; }
    public Color SearchHit { get; init; }
    public Color SearchActive { get; init; }
    public Color Cursor { get; init; }

    public static ThemePalette Dark { get; } = new()
    {
        Key = "dark",
        Background = Color.FromRgb(0x12, 0x15, 0x1B),
        Foreground = Color.FromRgb(0xD4, 0xDA, 0xE4),
        BrightForeground = Color.FromRgb(0xF5, 0xF8, 0xFC),
        Panel = Color.FromRgb(0x18, 0x1C, 0x24),
        PanelHover = Color.FromRgb(0x23, 0x29, 0x36),
        Border = Color.FromRgb(0x2E, 0x35, 0x42),
        Accent = Color.FromRgb(0x7C, 0x9E, 0xFF),
        Muted = Color.FromRgb(0x8A, 0x94, 0xA6),
        Selection = Color.FromArgb(0x55, 0x3F, 0x5F, 0xA8),
        SearchHit = Color.FromArgb(0x66, 0xE0, 0xB4, 0x5C),
        SearchActive = Color.FromArgb(0xB0, 0xF2, 0xC4, 0x6D),
        Cursor = Color.FromArgb(0xCC, 0x8F, 0xB2, 0xFF),
    };

    public static ThemePalette Light { get; } = new()
    {
        Key = "light",
        IsLight = true,
        Background = Color.FromRgb(0xFB, 0xFA, 0xF7),
        Foreground = Color.FromRgb(0x2A, 0x2F, 0x38),
        BrightForeground = Color.FromRgb(0x0F, 0x13, 0x19),
        Panel = Color.FromRgb(0xF2, 0xF0, 0xEA),
        PanelHover = Color.FromRgb(0xE8, 0xE5, 0xDD),
        Border = Color.FromRgb(0xD8, 0xD3, 0xC8),
        Accent = Color.FromRgb(0x35, 0x68, 0xD4),
        Muted = Color.FromRgb(0x6D, 0x74, 0x80),
        Selection = Color.FromArgb(0x55, 0x2E, 0x5F, 0xC4),
        SearchHit = Color.FromArgb(0x66, 0xE0, 0xA9, 0x3A),
        SearchActive = Color.FromArgb(0xB0, 0xC9, 0x8A, 0x1F),
        Cursor = Color.FromArgb(0xCC, 0x35, 0x68, 0xD4),
    };

    public static ThemePalette HighContrast { get; } = new()
    {
        Key = "contrast",
        Background = Color.FromRgb(0x00, 0x00, 0x00),
        Foreground = Color.FromRgb(0xFF, 0xFF, 0xFF),
        BrightForeground = Color.FromRgb(0xFF, 0xFF, 0xFF),
        Panel = Color.FromRgb(0x0C, 0x0C, 0x0C),
        PanelHover = Color.FromRgb(0x1C, 0x1C, 0x1C),
        Border = Color.FromRgb(0x66, 0x66, 0x66),
        Accent = Color.FromRgb(0xFF, 0xD2, 0x4A),
        Muted = Color.FromRgb(0xBE, 0xBE, 0xBE),
        Selection = Color.FromArgb(0x88, 0xFF, 0xD2, 0x4A),
        SearchHit = Color.FromArgb(0x80, 0xFF, 0xD2, 0x4A),
        SearchActive = Color.FromArgb(0xC0, 0xFF, 0x9A, 0x00),
        Cursor = Color.FromArgb(0xDD, 0xFF, 0xD2, 0x4A),
    };

    public static ThemePalette FromKey(string key) => key switch
    {
        "light" => Light,
        "contrast" => HighContrast,
        _ => Dark,
    };
}
