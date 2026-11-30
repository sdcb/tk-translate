namespace TKTranslate.Core;

/// <summary>Accepts a service root (<c>https://api.example.com/v1</c>) or a full <c>/chat/completions</c> URL.</summary>
public static class EndpointNormalizer
{
    private const string Suffix = "/chat/completions";

    public static string Normalize(string? endpoint)
    {
        var value = (endpoint ?? string.Empty).Trim().TrimEnd('/');
        if (value.Length == 0)
        {
            return value;
        }
        return value.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) ? value : value + Suffix;
    }
}
