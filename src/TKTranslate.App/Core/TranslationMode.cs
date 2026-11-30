namespace TKTranslate.Core;

/// <summary>The four translation tasks, chosen by the application from the input (ported from tinta-translate).</summary>
public enum TranslationMode
{
    ZhTerm,
    ZhText,
    EnTerm,
    EnText,
}

public static class TranslationModes
{
    private const string TextPunctuation = "\r\n.!?。！？,，;；:：";

    public static TranslationMode Detect(string? input)
    {
        input ??= string.Empty;
        int han = 0, latin = 0, nonSpace = 0, words = 0;
        bool inWord = false, punctuation = false;
        foreach (var c in input)
        {
            if (IsHan(c))
            {
                han++;
            }
            else if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
            {
                latin++;
            }
            if (TextPunctuation.Contains(c))
            {
                punctuation = true;
            }
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
            else
            {
                nonSpace++;
                if (!inWord)
                {
                    words++;
                    inWord = true;
                }
            }
        }

        var chinese = han > 0 && (latin == 0 || han * 2 >= latin);
        if (chinese)
        {
            return !punctuation && nonSpace <= 8 ? TranslationMode.ZhTerm : TranslationMode.ZhText;
        }
        return !punctuation && words <= 3 ? TranslationMode.EnTerm : TranslationMode.EnText;
    }

    private static bool IsHan(char c) =>
        c is >= '㐀' and <= '䶿' or >= '一' and <= '鿿' or >= '豈' and <= '﫿';

    public static string Key(this TranslationMode mode) => mode switch
    {
        TranslationMode.ZhTerm => "zh_term",
        TranslationMode.ZhText => "zh_text",
        TranslationMode.EnTerm => "en_term",
        _ => "en_text",
    };

    public static TranslationMode? FromKey(string? key) => key switch
    {
        "zh_term" => TranslationMode.ZhTerm,
        "zh_text" => TranslationMode.ZhText,
        "en_term" => TranslationMode.EnTerm,
        "en_text" => TranslationMode.EnText,
        _ => null,
    };

    public static bool IsChinese(this TranslationMode mode) => mode is TranslationMode.ZhTerm or TranslationMode.ZhText;

    public static bool IsTerm(this TranslationMode mode) => mode is TranslationMode.ZhTerm or TranslationMode.EnTerm;

    public static string Direction(this TranslationMode mode) => mode.IsChinese() ? "ZH→EN" : "EN→ZH";

    public static string Label(this TranslationMode mode) => mode switch
    {
        TranslationMode.ZhTerm => "中文词语",
        TranslationMode.ZhText => "中文段落",
        TranslationMode.EnTerm => "英文词语",
        _ => "英文段落",
    };
}
