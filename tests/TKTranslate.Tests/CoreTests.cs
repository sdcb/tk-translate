using System.Text.Json;
using TKTranslate.Core;

namespace TKTranslate.Tests;

public class TranslationModeTests
{
    [Theory]
    [InlineData("hello", TranslationMode.EnTerm)]
    [InlineData("take off now", TranslationMode.EnTerm)]
    [InlineData("take it off now", TranslationMode.EnText)]
    [InlineData("hello.", TranslationMode.EnText)]
    [InlineData("你好", TranslationMode.ZhTerm)]
    [InlineData("一二三四五六七八", TranslationMode.ZhTerm)]
    [InlineData("一二三四五六七八九", TranslationMode.ZhText)]
    [InlineData("你好，世界", TranslationMode.ZhText)]
    [InlineData("API 接口", TranslationMode.ZhTerm)]
    [InlineData("中 English", TranslationMode.EnTerm)]
    [InlineData("第一行\n第二行", TranslationMode.ZhText)]
    [InlineData("", TranslationMode.EnTerm)]
    public void Detect(string input, TranslationMode expected) => Assert.Equal(expected, TranslationModes.Detect(input));

    [Fact]
    public void SystemPromptJoinsCommonAndTask()
    {
        var prompt = Prompts.SystemPrompt(TranslationMode.ZhText);
        Assert.StartsWith(Prompts.Common + "\r\n\r\n", prompt);
        Assert.EndsWith(Prompts.ZhText, prompt);
    }
}

public class EndpointTests
{
    [Theory]
    [InlineData("https://api.example.com", "https://api.example.com/chat/completions")]
    [InlineData(" https://api.example.com/v1/ ", "https://api.example.com/v1/chat/completions")]
    [InlineData("https://x/v1/chat/completions", "https://x/v1/chat/completions")]
    [InlineData("https://x/v1/Chat/Completions/", "https://x/v1/Chat/Completions")]
    [InlineData("", "")]
    public void Normalize(string input, string expected) => Assert.Equal(expected, EndpointNormalizer.Normalize(input));
}

public class RequestBodyTests
{
    [Fact]
    public void HasStreamAndNoSampling()
    {
        using var doc = JsonDocument.Parse(ChatCompletionClient.BuildRequestBody("m", "sys", " 原文 \n"));
        var root = doc.RootElement;
        Assert.Equal("m", root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("stream").GetBoolean());
        Assert.True(root.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
        Assert.False(root.TryGetProperty("temperature", out _));
        Assert.Equal(" 原文 \n", root.GetProperty("messages")[1].GetProperty("content").GetString());
    }
}

public class SseParserTests
{
    private static List<StreamEvent> Feed(SseParser p, params string[] lines) => lines.SelectMany(p.ParseLine).ToList();

    [Fact]
    public void ReasoningThenContentThenUsage()
    {
        var p = new SseParser();
        var events = Feed(p,
            ": keep-alive",
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"think\"}}]}",
            "",
            "data:{\"choices\":[{\"delta\":{\"reasoning\":\"more\"}}]}",
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hel\"}}]}\r",
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"late\",\"content\":\"lo\"}}]}",
            "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"completion_tokens_details\":{\"reasoning_tokens\":3}}}",
            "data: [DONE]");
        Assert.Equal(
            ["Reasoning:think", "Reasoning:more", "Content:Hel", "Content:lo", "Usage:"],
            events.Select(e => $"{e.Kind}:{e.Text}"));
        var usage = events[^1].Usage!;
        Assert.Equal(10, usage.PromptTokens);
        Assert.Equal(5, usage.CompletionTokens);
        Assert.Equal(3, usage.ReasoningTokens);
        Assert.True(p.IsDone);
        p.EnsureComplete();
    }

    [Fact]
    public void MissingDoneFails()
    {
        var p = new SseParser();
        Feed(p, "data: {\"choices\":[{\"delta\":{\"content\":\"x\"}}]}");
        Assert.Throws<TranslationException>(p.EnsureComplete);
    }

    [Fact]
    public void NoContentFails()
    {
        var p = new SseParser();
        Feed(p, "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"x\"}}]}", "data: [DONE]");
        Assert.Throws<TranslationException>(p.EnsureComplete);
    }

    [Fact]
    public void InvalidJsonFails() =>
        Assert.Throws<TranslationException>(() => Feed(new SseParser(), "data: {oops"));

    [Fact]
    public void ErrorChunkSurfacesMessage()
    {
        var e = Assert.Throws<TranslationException>(() => Feed(new SseParser(), "data: {\"error\":{\"message\":\"quota\"}}"));
        Assert.Equal("quota", e.Message);
    }

    [Theory]
    [InlineData("{\"error\":{\"message\":\"bad key\"}}", "bad key")]
    [InlineData("{\"error\":\"nope\"}", "nope")]
    [InlineData("<html>", null)]
    public void ErrorBody(string body, string? expected) => Assert.Equal(expected, ChatCompletionClient.ExtractErrorMessage(body));
}
