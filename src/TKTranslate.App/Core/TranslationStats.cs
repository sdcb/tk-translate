using System.Globalization;

namespace TKTranslate.Core;

/// <summary>Usage and timing of one translation, saved with the history record.</summary>
public sealed class TranslationStats
{
    public long? PromptTokens { get; set; }
    public long? CompletionTokens { get; set; }
    public long? PromptCacheHitTokens { get; set; }
    public long? PromptCacheMissTokens { get; set; }
    public long? ReasoningTokens { get; set; }
    public double? FirstOutputMs { get; set; }
    public double? FirstContentMs { get; set; }
    public double? FinishedMs { get; set; }

    public void Apply(TokenUsage usage)
    {
        PromptTokens = usage.PromptTokens;
        CompletionTokens = usage.CompletionTokens;
        PromptCacheHitTokens = usage.PromptCacheHitTokens;
        PromptCacheMissTokens = usage.PromptCacheMissTokens;
        ReasoningTokens = usage.ReasoningTokens;
    }

    public string TokensText
    {
        get
        {
            if (PromptTokens is null && CompletionTokens is null)
            {
                return string.Empty;
            }
            var p = PromptTokens ?? 0;
            var c = CompletionTokens ?? 0;
            var r = ReasoningTokens is { } rt ? $"  R {rt}" : string.Empty;
            return string.Create(CultureInfo.InvariantCulture, $"P {p}  C {c}{r}  T {p + c}");
        }
    }

    public string LatencyText
    {
        get
        {
            var parts = new List<string>(2);
            if (FirstOutputMs is { } f)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"首字 {f / 1000:0.00}s"));
            }
            if (FirstContentMs is { } fc)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"正文 {fc / 1000:0.00}s"));
            }
            return string.Join("  ", parts);
        }
    }

    public string SpeedText
    {
        get
        {
            if (FinishedMs is not { } done)
            {
                return string.Empty;
            }
            var total = string.Create(CultureInfo.InvariantCulture, $"总计 {done / 1000:0.00}s");
            if (CompletionTokens is { } c && FirstOutputMs is { } first && done > first)
            {
                var rate = c / ((done - first) / 1000);
                return string.Create(CultureInfo.InvariantCulture, $"{rate:0.0} tok/s  {total}");
            }
            return total;
        }
    }
}
