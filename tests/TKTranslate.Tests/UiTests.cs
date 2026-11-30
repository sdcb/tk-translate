using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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

    private static void Save(MainWindow window, string name)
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
        vm.StatusText = "完成 · 英文词语 · deepseek-chat";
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

    [AvaloniaFact]
    public async Task Settings_dialog_opens_on_first_launch()
    {
        var (window, _, _) = Open(withProvider: false);
        await Settle(1500);
        Assert.NotEmpty(window.GetVisualDescendants().OfType<SettingsView>());
        Save(window, "settings");
    }
}
