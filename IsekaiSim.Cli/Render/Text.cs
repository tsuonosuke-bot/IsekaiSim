using System.Globalization;

namespace IsekaiSim.Cli.Render;

/// <summary>端末で日本語を含む表を揃えるための最低限の幅計算。</summary>
public static class Text
{
    /// <summary>全角を2、半角を1として数えた表示幅。</summary>
    public static int Width(string value)
    {
        int width = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(value);
        while (enumerator.MoveNext())
        {
            string element = (string)enumerator.Current;
            width += IsWide(char.ConvertToUtf32(element, 0)) ? 2 : 1;
        }
        return width;
    }

    public static string PadTo(string value, int width)
    {
        int pad = width - Width(value);
        return pad > 0 ? value + new string(' ', pad) : value;
    }

    public static string PadLeftTo(string value, int width)
    {
        int pad = width - Width(value);
        return pad > 0 ? new string(' ', pad) + value : value;
    }

    private static bool IsWide(int codePoint) =>
        codePoint is
            (>= 0x1100 and <= 0x115F) or
            (>= 0x2E80 and <= 0xA4CF) or
            (>= 0xAC00 and <= 0xD7A3) or
            (>= 0xF900 and <= 0xFAFF) or
            (>= 0xFE30 and <= 0xFE6F) or
            (>= 0xFF00 and <= 0xFF60) or
            (>= 0xFFE0 and <= 0xFFE6) or
            (>= 0x20000 and <= 0x3FFFD);

    /// <summary>個体数の読みやすい表記。</summary>
    public static string Count(double value)
    {
        if (value <= 0.0) return "-";
        if (value >= 100_000_000) return $"{value / 100_000_000:0.0}億";
        if (value >= 10_000) return $"{value / 10_000:0.0}万";
        if (value >= 1_000) return $"{value:#,0}";
        if (value >= 10) return $"{value:0}";
        return $"{value:0.0}";
    }
}
