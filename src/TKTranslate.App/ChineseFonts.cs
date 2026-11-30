using Avalonia;
using Avalonia.Media;

namespace TKTranslate;

/// <summary>
/// Chinese text in the system's Simplified Chinese font. Left to itself the system picks a fallback by the UI language:
/// on an English Windows that is Yu Gothic (Japanese: punctuation centred in the cell) for "，。" and Microsoft JhengHei
/// (Traditional Chinese) for the characters. Latin letters and general punctuation stay with the theme font.
/// </summary>
public static class ChineseFonts
{
    /// <summary>CJK radicals, symbols and punctuation, Han ideographs (with extension A), compatibility ideographs and full-width forms.</summary>
    private const string Ranges = "U+2E80-2FDF,U+3000-303F,U+3400-4DBF,U+4E00-9FFF,U+F900-FAFF,U+FF00-FFEF";

    public static AppBuilder UseChineseFonts(this AppBuilder builder)
    {
        string[] families =
            OperatingSystem.IsWindows() ? ["Microsoft YaHei UI", "Microsoft YaHei"] :
            OperatingSystem.IsMacOS() ? ["PingFang SC", "Hiragino Sans GB"] :
            ["Noto Sans CJK SC", "Source Han Sans SC", "WenQuanYi Micro Hei"];
        var range = UnicodeRange.Parse(Ranges);
        return builder.With(new FontManagerOptions
        {
            FontFallbacks = [.. families.Select(f => new FontFallback { FontFamily = new FontFamily(f), UnicodeRange = range })],
        });
    }
}