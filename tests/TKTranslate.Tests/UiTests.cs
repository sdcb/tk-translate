using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TKCode.Arc;
using TKTranslate.Core;
using TKTranslate.Services;
using TKTranslate.ViewModels;
using TKTranslate.Views;

namespace TKTranslate.Tests;

public sealed class UiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tktranslate-ui-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private (MainWindow Window, MainViewModel Vm, HistoryStore History) Open(bool withProvider)
    {
        var providers = new ProviderStore(Path.Combine(_dir, "providers.json"));
        if (withProvider)
        {
            providers.Replace([new Provider { Name = "DeepSeek", Endpoint = "https://api.example.com/v1", Model = "deepseek-chat", ApiKey = "k" }], null);
        }
        var history = new HistoryStore(Path.Combine(_dir, "history.jsonl"));
        var vm = new MainViewModel(providers, history, new ChatCompletionClient());
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 760 };
        window.Show();
        Pump();
        return (window, vm, history);
    }

    private static void Pump(int rounds = 5)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static async Task Settle(int ms = 600)
    {
        var stop = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < stop)
        {
            await Task.Delay(20);
            Pump(1);
        }
    }

    private static void Save(Avalonia.Controls.TopLevel window, string name)
    {
        var dir = Environment.GetEnvironmentVariable("TKTRANSLATE_SHOTS");
        if (string.IsNullOrEmpty(dir))
        {
            return;
        }
        Directory.CreateDirectory(dir);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(dir, name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    [AvaloniaFact]
    public async Task Main_window_shows_history_and_a_streamed_result()
    {
        var (window, vm, history) = Open(withProvider: true);
        history.Add("serendipity", "**serendipity** /ˌserənˈdɪpəti/", TranslationMode.EnTerm, "deepseek-chat", new TranslationStats());
        history.Add("今天天气很好，我们去公园散步吧。", "The weather is lovely today, let's go for a walk in the park.", TranslationMode.ZhText, "deepseek-chat", new TranslationStats());
        vm.ClearFiltersCommand.Execute(null);
        vm.SearchText = " ";
        await Settle(500);
        Assert.Equal(2, vm.HistoryItems.Count);

        vm.InputText = "ephemeral";
        Assert.Contains("英文词语", vm.ModeText);

        var output = (ITranslationOutput)window.GetVisualDescendants().OfType<MainView>().Single();
        output.BeginStream();
        vm.IsBusy = true;
        vm.IsThinking = true;
        vm.StatusText = "思考中… · 英文词语";
        output.AppendReasoning("The user wants the IPA, Chinese meanings and five examples for \"ephemeral\". ");
        output.AppendReasoning("It is an adjective meaning lasting a very short time…");
        await Settle(500);
        Save(window, "main-thinking");
        vm.IsThinking = false;
        vm.IsBusy = false;
        output.AppendContent("## ephemeral\n\n**/ɪˈfemərəl/**\n\n- *adj.* 短暂的；转瞬即逝的\n\n### 例句\n\n1. Fame in the internet age is often ephemeral.  \n   网络时代的名声往往转瞬即逝。\n");
        output.CompleteStream();
        vm.TokensText = "P 120  C 210  T 330";
        vm.LatencyText = "首字 0.42s  正文 0.42s";
        vm.SpeedText = "56.3 tok/s  总计 4.15s";
        vm.StatusText = "完成 · 英文词语";
        vm.StatusModelText = " · deepseek-chat";
        await Settle(1200);
        Save(window, "main-light");

        ArcTheme.Apply(t => t.Appearance(ArcAppearance.Dark));
        await Settle(800);
        Save(window, "main-dark");
        Assert.NotNull(window.GetVisualDescendants().OfType<Markdown>().Single());
    }

    [AvaloniaFact]
    public async Task Selecting_history_loads_it()
    {
        var (_, vm, history) = Open(withProvider: true);
        history.Add("apple", "苹果", TranslationMode.EnTerm, "m", new TranslationStats { CompletionTokens = 3, FinishedMs = 900 });
        vm.SearchText = "a";
        await Settle(500);
        vm.SelectHistoryCommand.Execute(vm.HistoryItems.Single());
        Assert.Equal("apple", vm.InputText);
        Assert.Equal("苹果", vm.ResultMarkdown);
        Assert.True(vm.HistoryItems.Single().IsSelected);

        await vm.DeleteHistoryCommand.ExecuteAsync(vm.HistoryItems.Single());
        Assert.Empty(vm.HistoryItems);
        Assert.Empty(history.All);
    }

    private sealed class FakeGitHub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"tag_name":"v1.1.0","body":"## 新功能\n\n- 自动更新：发现新版本后一键安装并重启\n- Windows / macOS / Linux / Android 安装包\n\n## 修复\n\n- 历史筛选在窄窗口下溢出","html_url":"https://github.com/sdcb/tk-translate/releases/tag/v1.1.0",
                     "assets":[{"name":"TKTranslate-1.1.0-win-x64-setup.exe","size":1,"browser_download_url":"https://x/s.exe"}]}
                    """),
            });
    }

    [AvaloniaFact]
    public async Task Update_badge_and_dialog()
    {
        var providers = new ProviderStore(Path.Combine(_dir, "providers.json"));
        providers.Replace([new Provider { Name = "DeepSeek", Endpoint = "https://api.example.com/v1", Model = "deepseek-chat", ApiKey = "k" }], null);
        var http = new HttpClient(new FakeGitHub());
        TKTranslate.Updates.SemVersion.TryParse("1.0.0", out var current);
        var updates = new TKTranslate.Updates.UpdateService(new TKTranslate.Updates.GitHubReleaseFeed(http), new TKTranslate.Updates.UpdateDownloader(http),
            new TKTranslate.Updates.WindowsUpdateInstaller(_dir, target: "win-x64"), current);
        var vm = new MainViewModel(providers, new HistoryStore(Path.Combine(_dir, "history.jsonl")), new ChatCompletionClient(), updates);
        var window = new MainWindow { DataContext = vm, Width = 1180, Height = 760 };
        window.Show();
        Pump();

        Assert.True(await updates.CheckAsync(manual: true));
        await Settle(800);
        Save(window, "update-badge");

        var view = window.GetVisualDescendants().OfType<MainView>().Single();
        _ = view.OpenUpdateAsync();
        await Settle(1200);
        Assert.NotEmpty(window.GetVisualDescendants().OfType<UpdateView>());
        Save(window, "update-dialog");
    }

    [AvaloniaFact]
    public async Task Phone_layout_moves_history_into_a_drawer()
    {
        TKTranslate.Platform.AppPlatform.IsMobile = true;
        try
        {
            var providers = new ProviderStore(Path.Combine(_dir, "providers.json"));
            providers.Replace([new Provider { Name = "DeepSeek", Endpoint = "https://api.example.com/v1", Model = "deepseek-chat", ApiKey = "k" }], null);
            var history = new HistoryStore(Path.Combine(_dir, "history.jsonl"));
            history.Add("serendipity", "**serendipity**", TranslationMode.EnTerm, "m", new TranslationStats());
            history.Add("今天天气很好，我们去公园散步吧。", "The weather is lovely today.", TranslationMode.ZhText, "m", new TranslationStats());
            var vm = new MainViewModel(providers, history, new ChatCompletionClient());
            var view = new MainView { DataContext = vm };
            var window = new Avalonia.Controls.Window { Content = view, Width = 400, Height = 820 };
            window.Show();
            await Settle(600);
            vm.InputText = "ephemeral";
            var output = (ITranslationOutput)view;
            output.BeginStream();
            var examples = string.Concat(Enumerable.Range(1, 5).Select(i => $"{i}. Fame in the internet age is often ephemeral.  \n   网络时代的名声往往转瞬即逝。\n\n"));
            output.AppendContent("## ephemeral\n\n**/ɪˈfemərəl/**\n\n- *adj.* 短暂的；转瞬即逝的\n\n### 例句\n\n" + examples);
            output.CompleteStream();
            vm.StatusText = "完成 · 中文词语";
            vm.StatusModelText = " · deepseek-flash";
            vm.TokensText = "P 128  C 729  R 512  T 857";
            await Settle(800);

            Assert.DoesNotContain(window.GetVisualDescendants().OfType<ResizablePanel>(), p => p.Id == "history");
            Save(window, "phone");

            // A long result scrolls inside the result panel.
            var scroll = view.GetVisualDescendants().OfType<Avalonia.Controls.ScrollViewer>().Single(s => s.Name == "OutputScroll");
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height, $"extent {scroll.Extent.Height} viewport {scroll.Viewport.Height}");
            // The token counts stay on screen; the status text trims instead.
            var tokens = view.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Single(b => b.Text == vm.TokensText);
            var right = Avalonia.VisualExtensions.TranslatePoint(tokens, new Avalonia.Point(tokens.Bounds.Width, 0), window)!.Value.X;
            Assert.True(right <= window.Width, $"tokens end at {right}, window is {window.Width}");
            var status = view.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Single(b => b.Name == "StatusLabel");
            var statusEnd = Avalonia.VisualExtensions.TranslatePoint(status, new Avalonia.Point(status.Bounds.Width, 0), window)!.Value.X;
            // One row: the model name is left out on a phone, and the status still ends before the counts.
            var tokensStart = Avalonia.VisualExtensions.TranslatePoint(tokens, default, window)!.Value.X;
            Assert.True(statusEnd <= tokensStart, $"status ends at {statusEnd}, tokens start at {tokensStart}");
            Assert.Equal(vm.StatusText, status.Inlines!.Text);
            // No selection on a phone (nothing could copy it): the result does not take touches.
            Assert.False(view.GetVisualDescendants().OfType<Markdown>().Single().IsHitTestVisible);

            var historyButton = window.GetVisualDescendants().OfType<TKCode.Arc.Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "历史记录");
            Assert.True(historyButton.IsVisible);
            historyButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            await Settle(900);
            Save(window, "phone-history");
            Assert.Equal(2, vm.HistoryItems.Count);
        }
        finally
        {
            TKTranslate.Platform.AppPlatform.IsMobile = false;
        }
    }

    [AvaloniaFact]
    public async Task Settings_dialog_opens_on_first_launch()
    {
        var (window, _, _) = Open(withProvider: false);
        await Settle(1500);
        Assert.NotEmpty(window.GetVisualDescendants().OfType<SettingsView>());
        Save(window, "settings");
    }

    [AvaloniaFact]
    public async Task Alt_S_triggers_translation()
    {
        (MainWindow window, MainViewModel vm, _) = Open(withProvider: true);
        vm.InputText = "hello";
        MainView view = window.GetVisualDescendants().OfType<MainView>().Single();
        KeyEventArgs keyArgs = new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.S,
            KeyModifiers = KeyModifiers.Alt,
        };
        view.RaiseEvent(keyArgs);
        await Settle(200);

        Assert.True(keyArgs.Handled);
        Assert.True(vm.IsBusy);
        vm.StopCommand.Execute(null);
        await Settle(500);

        vm.InputText = "world";
        Textarea inputBox = view.GetVisualDescendants().OfType<Textarea>().Single(t => t.Name == "InputBox");
        KeyEventArgs inputKeyArgs = new()
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.S,
            KeyModifiers = KeyModifiers.Alt,
        };
        inputBox.RaiseEvent(inputKeyArgs);
        await Settle(200);

        Assert.True(inputKeyArgs.Handled);
        Assert.True(vm.IsBusy);
        vm.StopCommand.Execute(null);
        await Settle(500);
    }
}
