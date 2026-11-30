namespace TKTranslate.Core;

/// <summary>The built-in prompts, copied verbatim from tinta-translate (src/translation.c).</summary>
public static class Prompts
{
    public const string Common =
        "You are a precise English-Chinese translator. The application has already classified the input and " +
        "selected the task. Follow that task exactly. Return concise Markdown only. Do not add a preface, meta " +
        "commentary, or unrelated explanation.";

    public const string ZhTerm =
        "Task: The input is a Chinese word or short expression. Give its common English translations with parts " +
        "of speech and General American IPA for each English rendering, then exactly five natural English example " +
        "sentences. Put the Simplified Chinese translation immediately below each example.";

    public const string ZhText =
        "Task: Translate the Chinese sentence or paragraph into natural English. Output only the translation and " +
        "preserve paragraphs, lists, emphasis, links, and other Markdown structure.";

    public const string EnTerm =
        "Task: The input is an English word or short expression. Give its General American IPA, then its common " +
        "Simplified Chinese meanings with parts of speech, then exactly five natural English example sentences. Put " +
        "the Simplified Chinese translation immediately below each example.";

    public const string EnText =
        "Task: Translate the English sentence or paragraph into natural Simplified Chinese. Output only the " +
        "translation and preserve paragraphs, lists, emphasis, links, and other Markdown structure.";

    public static string SystemPrompt(TranslationMode mode) => Common + "\r\n\r\n" + mode switch
    {
        TranslationMode.ZhTerm => ZhTerm,
        TranslationMode.ZhText => ZhText,
        TranslationMode.EnTerm => EnTerm,
        _ => EnText,
    };
}
