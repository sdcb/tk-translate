using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TKTranslate.Core;
using TKTranslate.Services;
using TKTranslate.Updates;

namespace TKTranslate.ViewModels;

/// <summary>The output area (the Markdown control lives in the view; it is driven imperatively).</summary>
public interface ITranslationOutput
{
    void BeginStream();
    void AppendReasoning(string text);
    void AppendContent(string text);
    void CompleteStream();
    void ShowDocument(string markdown);
}

/// <summary>What the view does for the view model: dialogs and notifications.</summary>
public interface IShellInteraction
{
    Task<bool> ConfirmAsync(string title, string description, string confirmText, bool danger);
    void Notify(string title, string? description, bool error);
    Task OpenSettingsAsync();
    Task OpenUpdateAsync();
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ProviderStore _providers;
    private readonly HistoryStore _history;
    private readonly ChatCompletionClient _client;
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _clock;
    private CancellationTokenSource? _running;
    private int _searchGeneration;
    private bool _syncingProvider;

    public MainViewModel(ProviderStore providers, HistoryStore history, ChatCompletionClient client, UpdateService? updates = null)
    {
        Updates = updates ?? new UpdateService(new GitHubReleaseFeed(), new UpdateDownloader(), installer: null);
        _providers = providers;
        _history = history;
        _client = client;
        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _searchDebounce.Tick += (_, _) =>
        {
            _searchDebounce.Stop();
            _ = RefreshHistoryAsync();
        };
        _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _clock.Tick += (_, _) =>
        {
            foreach (var item in HistoryItems)
            {
                item.RefreshTime();
            }
        };
        _clock.Start();
        _providers.Changed += (_, _) => LoadProviders();
        LoadProviders();
        _ = RefreshHistoryAsync();
    }

    /// <summary>Checks for and installs new versions (the title bar's "new version" button).</summary>
    public UpdateService Updates { get; }

    public ITranslationOutput? Output { get; set; }

    public IShellInteraction? Shell { get; set; }

    // ---- Providers ----------------------------------------------------------------------------------------------

    public ObservableCollection<Provider> Providers { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProvider))]
    private Provider? _selectedProvider;

    public bool HasProvider => SelectedProvider is not null;

    public bool NeedsSetup => !_providers.Providers.Any(p => p.IsComplete);

    private void LoadProviders()
    {
        _syncingProvider = true;
        Providers.Clear();
        foreach (var p in _providers.Providers)
        {
            Providers.Add(p);
        }
        SelectedProvider = _providers.Active;
        _syncingProvider = false;
        OnPropertyChanged(nameof(NeedsSetup));
    }

    partial void OnSelectedProviderChanged(Provider? value)
    {
        if (!_syncingProvider && value is not null)
        {
            _providers.SetActive(value.Id);
        }
    }

    // ---- Input --------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeText), nameof(HasInput), nameof(CharCountText))]
    private string _inputText = string.Empty;

    public bool HasInput => !string.IsNullOrWhiteSpace(InputText);

    public string ModeText
    {
        get
        {
            if (!HasInput)
            {
                return "自动识别";
            }
            var mode = TranslationModes.Detect(InputText);
            return $"{mode.Label()} · {(mode.IsChinese() ? "中 → 英" : "英 → 中")}";
        }
    }

    public string CharCountText => $"{InputText.Length} 字符";

    [RelayCommand]
    private void ClearInput()
    {
        InputText = string.Empty;
    }

    // ---- Translation --------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isThinking;

    [ObservableProperty]
    private string _statusText = "就绪";

    /// <summary>" · model" after the status; left out on a phone, where the status bar is one short row.</summary>
    [ObservableProperty]
    private string _statusModelText = string.Empty;

    [ObservableProperty]
    private string _tokensText = string.Empty;

    [ObservableProperty]
    private string _latencyText = string.Empty;

    [ObservableProperty]
    private string _speedText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    private string _resultMarkdown = string.Empty;

    public bool HasResult => ResultMarkdown.Length > 0;

    public string ActionText => IsBusy ? "停止" : "翻译";

    [RelayCommand]
    private async Task TranslateOrStopAsync()
    {
        if (IsBusy)
        {
            Stop();
            return;
        }
        await TranslateAsync();
    }

    [RelayCommand]
    private void Stop() => _running?.Cancel();

    private async Task TranslateAsync()
    {
        if (!HasInput)
        {
            return;
        }
        var provider = SelectedProvider;
        if (provider is null || !provider.IsComplete)
        {
            Shell?.Notify("请先配置 AI 服务", "需要填写 Endpoint、Model 和 API Key。", error: true);
            if (Shell is not null)
            {
                await Shell.OpenSettingsAsync();
            }
            return;
        }

        var source = InputText;
        var mode = TranslationModes.Detect(source);
        var label = mode.Label();
        var stats = new TranslationStats();
        var content = new System.Text.StringBuilder();
        using var cts = new CancellationTokenSource();
        _running = cts;
        IsBusy = true;
        IsThinking = false;
        SelectedHistory = null;
        ResultMarkdown = string.Empty;
        TokensText = LatencyText = SpeedText = StatusModelText = string.Empty;
        StatusText = $"翻译中 · {label}";
        Output?.BeginStream();

        var stopped = false;
        double elapsed = 0;
        try
        {
            var endpoint = new ChatEndpoint(provider.Endpoint, provider.Model, provider.ApiKey);
            await foreach (var e in _client.StreamAsync(endpoint, Prompts.SystemPrompt(mode), source, cts.Token))
            {
                elapsed = e.ElapsedMs;
                switch (e.Kind)
                {
                    case StreamEventKind.Reasoning:
                        stats.FirstOutputMs ??= e.ElapsedMs;
                        IsThinking = true;
                        StatusText = $"思考中… · {label}";
                        Output?.AppendReasoning(e.Text!);
                        break;
                    case StreamEventKind.Content:
                        stats.FirstOutputMs ??= e.ElapsedMs;
                        if (stats.FirstContentMs is null)
                        {
                            stats.FirstContentMs = e.ElapsedMs;
                            IsThinking = false;
                            StatusText = $"输出中… · {label}";
                        }
                        content.Append(e.Text);
                        Output?.AppendContent(e.Text!);
                        break;
                    case StreamEventKind.Usage:
                        stats.Apply(e.Usage!);
                        TokensText = stats.TokensText;
                        break;
                }
                LatencyText = stats.LatencyText;
            }
            stats.FinishedMs = elapsed;
            Output?.CompleteStream();
            ResultMarkdown = content.ToString();
            ShowStats(stats);
            StatusText = $"完成 · {label}";
            StatusModelText = $" · {provider.Model}";
            var record = _history.Add(source, ResultMarkdown, mode, provider.Model, stats);
            await RefreshHistoryAsync(record.Id);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            stopped = true;
        }
        catch (TranslationException e)
        {
            StatusText = "翻译失败";
            Shell?.Notify("翻译失败", e.Message, error: true);
        }
        catch (Exception e)
        {
            StatusText = "翻译失败";
            Shell?.Notify("翻译失败", e.Message, error: true);
        }
        finally
        {
            if (ResultMarkdown.Length == 0)
            {
                Output?.CompleteStream();
                ResultMarkdown = content.ToString();
            }
            if (stopped)
            {
                StatusText = "已停止";
            }
            IsThinking = false;
            IsBusy = false;
            _running = null;
        }
    }

    private void ShowStats(TranslationStats stats)
    {
        TokensText = stats.TokensText;
        LatencyText = stats.LatencyText;
        SpeedText = stats.SpeedText;
    }

    [RelayCommand]
    private Task OpenUpdateAsync() => Shell?.OpenUpdateAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private Task OpenSettingsAsync() => Shell?.OpenSettingsAsync() ?? Task.CompletedTask;

    // ---- History ------------------------------------------------------------------------------------------------

    public ObservableCollection<HistoryItemViewModel> HistoryItems { get; } = [];

    public IReadOnlyList<string> DirectionFilters { get; } = ["全部方向", "中 → 英", "中 → 英 · 词", "英 → 中", "英 → 中 · 词"];

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string? _directionFilter = "全部方向";

    [ObservableProperty]
    private DateOnly? _dateFilter;

    [ObservableProperty]
    private HistoryItemViewModel? _selectedHistory;

    [ObservableProperty]
    private string _historyCountText = string.Empty;

    [ObservableProperty]
    private bool _isHistoryEmpty = true;

    partial void OnSearchTextChanged(string value) => RestartSearch();

    partial void OnDirectionFilterChanged(string? value) => _ = RefreshHistoryAsync();

    partial void OnDateFilterChanged(DateOnly? value) => _ = RefreshHistoryAsync();

    private void RestartSearch()
    {
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    partial void OnSelectedHistoryChanged(HistoryItemViewModel? oldValue, HistoryItemViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }
        if (newValue is null)
        {
            return;
        }
        newValue.IsSelected = true;
        if (IsBusy)
        {
            return;
        }
        var record = newValue.Record;
        InputText = record.Source;
        ResultMarkdown = record.ResultMarkdown;
        Output?.ShowDocument(record.ResultMarkdown);
        var stats = record.Stats?.ToStats() ?? new TranslationStats();
        ShowStats(stats);
        var label = record.Mode?.Label() ?? record.Direction ?? string.Empty;
        StatusText = $"历史 · {label}";
        StatusModelText = record.Model is { Length: > 0 } m ? " · " + m : string.Empty;
    }

    [RelayCommand]
    private void SelectHistory(HistoryItemViewModel? item)
    {
        if (!IsBusy)
        {
            SelectedHistory = item;
        }
    }

    [RelayCommand]
    private async Task DeleteHistoryAsync(HistoryItemViewModel? item)
    {
        item ??= SelectedHistory;
        if (item is null || IsBusy)
        {
            return;
        }
        try
        {
            _history.Delete(item.Record.Id);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Shell?.Notify("删除失败", e.Message, error: true);
            return;
        }
        if (SelectedHistory == item)
        {
            SelectedHistory = null;
        }
        await RefreshHistoryAsync();
    }

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        if (IsBusy || Shell is null || _history.All.Count == 0)
        {
            return;
        }
        if (!await Shell.ConfirmAsync("清空全部历史？", "所有翻译记录都会被删除，且无法恢复。", "清空", danger: true))
        {
            return;
        }
        try
        {
            _history.Clear();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Shell.Notify("清空失败", e.Message, error: true);
            return;
        }
        SelectedHistory = null;
        _searchDebounce.Stop();
        SearchText = string.Empty;
        DirectionFilter = DirectionFilters[0];
        DateFilter = null;
        await RefreshHistoryAsync();
        Shell.Notify("历史已清空", null, error: false);
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SearchText = string.Empty;
        DirectionFilter = DirectionFilters[0];
        DateFilter = null;
    }

    private HistoryDirectionFilter CurrentDirection => Array.IndexOf(DirectionFilters.ToArray(), DirectionFilter) switch
    {
        1 => HistoryDirectionFilter.ZhToEn,
        2 => HistoryDirectionFilter.ZhTermToEn,
        3 => HistoryDirectionFilter.EnToZh,
        4 => HistoryDirectionFilter.EnTermToZh,
        _ => HistoryDirectionFilter.All,
    };

    private async Task RefreshHistoryAsync(string? selectId = null)
    {
        var generation = ++_searchGeneration;
        var query = SearchText;
        var direction = CurrentDirection;
        DateTime? date = DateFilter?.ToDateTime(TimeOnly.MinValue);
        var records = await Task.Run(() => _history.Search(query, direction, date));
        if (generation != _searchGeneration)
        {
            return; // a newer search started meanwhile
        }

        var keepId = selectId ?? SelectedHistory?.Record.Id;
        HistoryItems.Clear();
        HistoryItemViewModel? keep = null;
        foreach (var r in records)
        {
            var item = new HistoryItemViewModel(r);
            if (r.Id == keepId)
            {
                keep = item;
                item.IsSelected = true;
            }
            HistoryItems.Add(item);
        }
#pragma warning disable MVVMTK0034 // set the field directly: selecting here must not reload the output
        if (selectId is not null)
        {
            // Mark the new record without reloading the output that is already shown.
            SetProperty(ref _selectedHistory, keep, nameof(SelectedHistory));
        }
        else if (SelectedHistory is not null && keep is null)
        {
            SetProperty(ref _selectedHistory, null, nameof(SelectedHistory));
        }
        else if (keep is not null)
        {
            SetProperty(ref _selectedHistory, keep, nameof(SelectedHistory));
        }
#pragma warning restore MVVMTK0034
        IsHistoryEmpty = HistoryItems.Count == 0;
        var filtered = query.Trim().Length > 0 || direction != HistoryDirectionFilter.All || date is not null;
        HistoryCountText = filtered ? $"找到 {HistoryItems.Count} 条" : $"共 {HistoryItems.Count} 条";
    }
}
