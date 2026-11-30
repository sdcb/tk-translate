using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace TKTranslate.Core;

/// <summary>Token usage reported by the endpoint (<c>stream_options.include_usage</c>).</summary>
public sealed record TokenUsage(
    long PromptTokens,
    long CompletionTokens,
    long? PromptCacheHitTokens,
    long? PromptCacheMissTokens,
    long? ReasoningTokens);

public enum StreamEventKind
{
    Reasoning,
    Content,
    Usage,
}

/// <summary>One item of a streamed reply. <see cref="ElapsedMs"/> is measured from just before the request was sent.</summary>
public sealed record StreamEvent(StreamEventKind Kind, string? Text, TokenUsage? Usage, double ElapsedMs);

/// <summary>A failure the person should see (HTTP error, malformed stream, missing content).</summary>
public sealed class TranslationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The remote endpoint to call.</summary>
public sealed record ChatEndpoint(string Endpoint, string Model, string ApiKey);

/// <summary>
/// Streams an OpenAI-compatible <c>/chat/completions</c> reply, with the request and SSE rules of tinta-translate
/// (src/llm.c): no sampling fields, <c>reasoning_content</c> (or <c>reasoning</c>) before content, reasoning dropped
/// once content starts, <c>[DONE]</c> required and at least some content required.
/// </summary>
public sealed class ChatCompletionClient
{
    private static readonly HttpClient s_http = CreateHttpClient();
    private readonly HttpClient _http;

    public ChatCompletionClient(HttpClient? http = null) => _http = http ?? s_http;

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = System.Net.DecompressionMethods.All,
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TKTranslate/1.0");
        return client;
    }

    /// <summary>Receiving stops when no data arrives for this long (tinta's 120 s receive timeout).</summary>
    public TimeSpan ReceiveTimeout { get; init; } = TimeSpan.FromSeconds(120);

    public static string BuildRequestBody(string model, string systemPrompt, string userText)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("model", model);
            w.WriteBoolean("stream", true);
            w.WriteStartArray("messages");
            w.WriteStartObject();
            w.WriteString("role", "system");
            w.WriteString("content", systemPrompt);
            w.WriteEndObject();
            w.WriteStartObject();
            w.WriteString("role", "user");
            w.WriteString("content", userText);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteStartObject("stream_options");
            w.WriteBoolean("include_usage", true);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    public async IAsyncEnumerable<StreamEvent> StreamAsync(
        ChatEndpoint endpoint,
        string systemPrompt,
        string userText,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var url = EndpointNormalizer.Normalize(endpoint.Endpoint);
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new TranslationException($"无效的 Endpoint：{endpoint.Endpoint}");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = new StringContent(BuildRequestBody(endpoint.Model, systemPrompt, userText), Encoding.UTF8, "application/json"),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", endpoint.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        var clock = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ReceiveTimeout);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TranslationException("请求超时。");
        }
        catch (HttpRequestException e)
        {
            throw new TranslationException($"网络请求失败：{e.Message}", e);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new TranslationException(ExtractErrorMessage(body) ?? $"HTTP 请求失败，状态码 {(int)response.StatusCode}。");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var parser = new SseParser();
            while (true)
            {
                timeout.CancelAfter(ReceiveTimeout);
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TranslationException("接收响应超时。");
                }
                catch (IOException e) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TranslationException($"读取响应失败：{e.Message}", e);
                }
                if (line is null)
                {
                    break;
                }
                foreach (var item in parser.ParseLine(line))
                {
                    yield return item with { ElapsedMs = clock.Elapsed.TotalMilliseconds };
                }
                if (parser.IsDone)
                {
                    break;
                }
            }
            parser.EnsureComplete();
        }
    }

    /// <summary>Reads <c>error.message</c> (or a top-level <c>message</c>) from an error body.</summary>
    public static string? ExtractErrorMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("error", out var error))
                {
                    if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                    {
                        return m.GetString();
                    }
                    if (error.ValueKind == JsonValueKind.String)
                    {
                        return error.GetString();
                    }
                }
                if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                {
                    return msg.GetString();
                }
            }
        }
        catch (JsonException)
        {
        }
        return null;
    }
}

/// <summary>Line-by-line SSE parser for chat-completion chunks; separate from the HTTP code so it can be tested.</summary>
public sealed class SseParser
{
    private bool _contentStarted;

    public bool IsDone { get; private set; }

    public bool HasContent => _contentStarted;

    public IEnumerable<StreamEvent> ParseLine(string line)
    {
        if (IsDone)
        {
            return [];
        }
        line = line.TrimEnd('\r');
        if (!line.StartsWith("data:", StringComparison.Ordinal))
        {
            return [];
        }
        var data = line.AsSpan(5).TrimStart(" \t");
        if (data.IsEmpty)
        {
            return [];
        }
        if (data.SequenceEqual("[DONE]"))
        {
            IsDone = true;
            return [];
        }

        var events = new List<StreamEvent>(2);
        try
        {
            using var doc = JsonDocument.Parse(data.ToString());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new TranslationException("无效或不支持的 SSE 响应。");
            }
            if (root.TryGetProperty("error", out _))
            {
                throw new TranslationException(ChatCompletionClient.ExtractErrorMessage(data.ToString()) ?? "服务返回了错误。");
            }
            if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                var choice = choices[0];
                if (choice.ValueKind == JsonValueKind.Object && choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object)
                {
                    var reasoning = NonEmptyString(delta, "reasoning_content") ?? NonEmptyString(delta, "reasoning");
                    if (reasoning is not null && !_contentStarted)
                    {
                        events.Add(new StreamEvent(StreamEventKind.Reasoning, reasoning, null, 0));
                    }
                    var content = NonEmptyString(delta, "content");
                    if (content is not null)
                    {
                        _contentStarted = true;
                        events.Add(new StreamEvent(StreamEventKind.Content, content, null, 0));
                    }
                }
            }
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                events.Add(new StreamEvent(StreamEventKind.Usage, null, ReadUsage(usage), 0));
            }
        }
        catch (JsonException e)
        {
            throw new TranslationException("无效或不支持的 SSE 响应。", e);
        }
        return events;
    }

    public void EnsureComplete()
    {
        if (!IsDone)
        {
            throw new TranslationException("响应流在 [DONE] 之前结束。");
        }
        if (!_contentStarted)
        {
            throw new TranslationException("响应中没有最终内容。");
        }
    }

    private static string? NonEmptyString(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static long? Number(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static TokenUsage ReadUsage(JsonElement usage)
    {
        var reasoning = Number(usage, "reasoning_tokens");
        if (reasoning is null && usage.TryGetProperty("completion_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object)
        {
            reasoning = Number(details, "reasoning_tokens");
        }
        return new TokenUsage(
            Number(usage, "prompt_tokens") ?? 0,
            Number(usage, "completion_tokens") ?? 0,
            Number(usage, "prompt_cache_hit_tokens"),
            Number(usage, "prompt_cache_miss_tokens"),
            reasoning);
    }
}
