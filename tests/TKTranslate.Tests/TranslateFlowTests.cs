using System.Net;
using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TKTranslate.Core;
using TKTranslate.Services;
using TKTranslate.ViewModels;

namespace TKTranslate.Tests;

/// <summary>The whole translate flow of the view model against a fake OpenAI-compatible endpoint.</summary>
public sealed class TranslateFlowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tktranslate-flow-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public string? LastBody { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return await respond(request, cancellationToken);
        }
    }

    private sealed class RecordingOutput : ITranslationOutput
    {
        public StringBuilder Content { get; } = new();
        public StringBuilder Reasoning { get; } = new();
        public void BeginStream() { Content.Clear(); Reasoning.Clear(); }
        public void AppendReasoning(string text) => Reasoning.Append(text);
        public void AppendContent(string text) => Content.Append(text);
        public void CompleteStream() { }
        public void ShowDocument(string markdown) { Content.Clear().Append(markdown); }
    }

    private static HttpResponseMessage Sse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream"),
    };

    private (MainViewModel Vm, HistoryStore History, RecordingOutput Output) Create(FakeHandler handler)
    {
        var providers = new ProviderStore(Path.Combine(_dir, "providers.json"));
        providers.Replace([new Provider { Name = "Fake", Endpoint = "https://fake.test/v1", Model = "fake-model", ApiKey = "secret" }], null);
        var history = new HistoryStore(Path.Combine(_dir, "history.jsonl"));
        var vm = new MainViewModel(providers, history, new ChatCompletionClient(new HttpClient(handler)));
        var output = new RecordingOutput();
        vm.Output = output;
        return (vm, history, output);
    }

    [AvaloniaFact]
    public async Task A_translation_streams_and_is_saved()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(Sse(
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"hmm\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"你\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"好\"}}]}\n\n" +
            "data: {\"choices\":[],\"usage\":{\"prompt_tokens\":7,\"completion_tokens\":2}}\n\n" +
            "data: [DONE]\n\n")));
        var (vm, history, output) = Create(handler);
        vm.InputText = "hello";

        await vm.TranslateOrStopCommand.ExecuteAsync(null);

        Assert.Equal("https://fake.test/v1/chat/completions", handler.LastRequest!.RequestUri!.ToString());
        Assert.Equal("Bearer secret", handler.LastRequest.Headers.Authorization!.ToString());
        Assert.Contains("\"model\":\"fake-model\"", handler.LastBody);
        Assert.Contains(Prompts.EnTerm.Replace("\"", "\\u0022")[..20], handler.LastBody);
        Assert.Equal("hmm", output.Reasoning.ToString());
        Assert.Equal("你好", output.Content.ToString());
        Assert.Equal("你好", vm.ResultMarkdown);
        Assert.False(vm.IsBusy);
        Assert.Contains("P 7", vm.TokensText);

        var record = Assert.Single(history.All);
        Assert.Equal("hello", record.Source);
        Assert.Equal("en_term", record.InputMode);
        Assert.Equal("fake-model", record.Model);
        Dispatcher.UIThread.RunJobs();
        Assert.Single(vm.HistoryItems);
    }

    [AvaloniaFact]
    public async Task Stopping_saves_nothing()
    {
        var started = new TaskCompletionSource();
        var handler = new FakeHandler(async (_, ct) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        });
        var (vm, history, _) = Create(handler);
        vm.InputText = "你好，世界";

        var run = vm.TranslateOrStopCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(vm.IsBusy);
        vm.StopCommand.Execute(null);
        await run;

        Assert.False(vm.IsBusy);
        Assert.Equal("已停止", vm.StatusText);
        Assert.Empty(history.All);
    }

    [AvaloniaFact]
    public async Task An_http_error_is_reported()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("{\"error\":{\"message\":\"Invalid API key\"}}"),
        }));
        var (vm, history, _) = Create(handler);
        string? reported = null;
        vm.Shell = new FakeShell(m => reported = m);
        vm.InputText = "hello";

        await vm.TranslateOrStopCommand.ExecuteAsync(null);

        Assert.Equal("Invalid API key", reported);
        Assert.Equal("翻译失败", vm.StatusText);
        Assert.Empty(history.All);
    }

    private sealed class FakeShell(Action<string?> onError) : IShellInteraction
    {
        public Task<bool> ConfirmAsync(string title, string description, string confirmText, bool danger) => Task.FromResult(true);
        public void Notify(string title, string? description, bool error)
        {
            if (error)
            {
                onError(description);
            }
        }
        public Task OpenSettingsAsync() => Task.CompletedTask;
        public Task OpenUpdateAsync() => Task.CompletedTask;
    }
}
