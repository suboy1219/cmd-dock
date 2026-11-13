using System.Globalization;

namespace CmdDock.Terminal;

[Flags]
public enum CellStyle : ushort
{
    None = 0,
    Bold = 1,
    Dim = 2,
    Italic = 4,
    Underline = 8,
    Blink = 16,
    Reverse = 32,
    Hidden = 64,
    Strike = 128,
    Wide = 256,
    WideTail = 512,
}

public struct TerminalCell
{
    public string Text;
    public uint Fg;
    public uint Bg;
    public CellStyle Style;

    public bool IsBlank => Text is " " or "" && Style == CellStyle.None;
}

public sealed class TerminalLine
{
    public TerminalCell[] Cells;
    public bool Wrapped;

    public TerminalLine(int columns)
    {
        Cells = Create(columns);
    }

    public static TerminalCell[] Create(int columns)
    {
        var cells = new TerminalCell[Math.Max(1, columns)];
        for (var i = 0; i < cells.Length; i++)
        {
            cells[i] = new TerminalCell { Text = " ", Fg = 0, Bg = 0, Style = CellStyle.None };
        }

        return cells;
    }
}

public static class CharWidth
{
    public static int Measure(int codePoint)
    {
        if (codePoint == 0)
        {
            return 0;
        }

        if (codePoint < 32 || (codePoint >= 0x7F && codePoint < 0xA0))
        {
            return 0;
        }

        var category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
        if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
        {
            return 0;
        }

        return IsWide(codePoint) ? 2 : 1;
    }

    public static bool IsWide(int cp)
    {
        return cp is >= 0x1100 and <= 0x115F
            or >= 0x2E80 and <= 0x303E
            or >= 0x3041 and <= 0x33FF
            or >= 0x3400 and <= 0x4DBF
            or >= 0x4E00 and <= 0x9FFF
            or >= 0xA000 and <= 0xA4CF
            or >= 0xA960 and <= 0xA97F
            or >= 0xAC00 and <= 0xD7A3
            or >= 0xF900 and <= 0xFAFF
            or >= 0xFE10 and <= 0xFE19
            or >= 0xFE30 and <= 0xFE6F
            or >= 0xFF00 and <= 0xFF60
            or >= 0xFFE0 and <= 0xFFE6
            or >= 0x1F300 and <= 0x1F64F
            or >= 0x1F900 and <= 0x1F9FF
            or >= 0x1FA70 and <= 0x1FAFF
            or >= 0x20000 and <= 0x2FFFD
            or >= 0x30000 and <= 0x3FFFD;
    }
}

public static class TerminalPalette
{
    public static readonly uint[] Standard =
    {
        0xFF262B33, 0xFFF07178, 0xFFA6D189, 0xFFE5C07B,
        0xFF82AAFF, 0xFFC792EA, 0xFF7FDBCA, 0xFFC8D0DC,
        0xFF5B6472, 0xFFFF8A93, 0xFFBFE3A0, 0xFFF5D79B,
        0xFF9DC1FF, 0xFFD9A7F2, 0xFF9BE8DC, 0xFFF4F7FB,
    };

    public static readonly uint[] LightStandard =
    {
        0xFF2F343D, 0xFFC0392B, 0xFF2E7D32, 0xFF8A6D00,
        0xFF2F5FBF, 0xFF8E3A8C, 0xFF0F7C86, 0xFF6B7280,
        0xFF7A8290, 0xFFD94336, 0xFF3E9B47, 0xFFA98500,
        0xFF4A7FE0, 0xFFB052AE, 0xFF1E9AA6, 0xFF1F242C,
    };

    public static uint Resolve(uint argb, bool light)
    {
        if (!light)
        {
            return argb;
        }

        for (var i = 0; i < Standard.Length; i++)
        {
            if (Standard[i] == argb)
            {
                return LightStandard[i];
            }
        }

        return argb;
    }

    public static uint From256(int index)
    {
        if (index < 0)
        {
            return 0;
        }

        if (index < 16)
        {
            return Standard[index];
        }

        if (index < 232)
        {
            var value = index - 16;
            var r = value / 36;
            var g = (value % 36) / 6;
            var b = value % 6;
            return 0xFF000000u | (uint)(ToLevel(r) << 16) | (uint)(ToLevel(g) << 8) | (uint)ToLevel(b);
        }

        if (index < 256)
        {
            var gray = 8 + (index - 232) * 10;
            return 0xFF000000u | (uint)(gray << 16) | (uint)(gray << 8) | (uint)gray;
        }

        return 0;
    }

    private static int ToLevel(int value) => value == 0 ? 0 : 55 + value * 40;
}

public readonly record struct SearchMatch(int Line, int StartColumn, int EndColumn);
