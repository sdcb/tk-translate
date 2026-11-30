using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TKCode.Arc;
using TKTranslate.Core;
using TKTranslate.Models;
using TKTranslate.Services;
using TKTranslate.Settings;
using TKTranslate.Updates;

namespace TKTranslate.ViewModels;

/// <summary>An editable copy of a provider.</summary>
public sealed partial class ProviderEditItem : ObservableObject
{
    public ProviderEditItem(Provider p)
    {
        Id = p.Id;
        _name = p.Name;
        _endpoint = p.Endpoint;
        _model = p.Model;
        _apiKey = p.ApiKey;
    }

    public string Id { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Host))]
    private string _endpoint;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    private string _model;

    [ObservableProperty]
    private string _apiKey;

    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isSelected;

    public string Title => !string.IsNullOrWhiteSpace(Name) ? Name : !string.IsNullOrWhiteSpace(Model) ? Model : "未命名";

    /// <summary>How this system keeps the key (DPAPI, keychain, ...).</summary>
    public string KeyStorageText => TKTranslate.Platform.AppPlatform.Secrets.Description;

    public string Host => Uri.TryCreate(EndpointNormalizer.Normalize(Endpoint), UriKind.Absolute, out var u) ? u.Host : "未设置 Endpoint";

    public Provider ToProvider() => new()
    {
        Id = Id, Name = Name.Trim(), Endpoint = Endpoint.Trim(), Model = Model.Trim(), ApiKey = ApiKey.Trim(),
    };
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ProviderStore _store;
    private readonly ChatCompletionClient _client;
    private bool _syncingTheme;

    public SettingsViewModel(ProviderStore store, ChatCompletionClient client, UpdateService? updates = null)
    {
        Updates = updates ?? new UpdateService(new GitHubReleaseFeed(), new UpdateDownloader(), installer: null);
        _includePreviews = AppSettings.Current.IncludePreviews;
        _store = store;
        _client = client;
        foreach (var p in store.Providers)
        {
            Items.Add(new ProviderEditItem(p) { IsActive = p.Id == store.Active?.Id });
        }
        if (Items.Count == 0)
        {
            Add();
        }
        Selected = Items.FirstOrDefault(i => i.IsActive) ?? Items[0];
        ShowTheme(ArcTheme.State);
    }

    public ObservableCollection<ProviderEditItem> Items { get; } = [];

    // ---- About & updates ----------------------------------------------------------------------------------------

    public UpdateService Updates { get; }

    [ObservableProperty]
    private bool _includePreviews;

    partial void OnIncludePreviewsChanged(bool value)
    {
        AppSettings.Current.IncludePreviews = value;
        AppSettings.Current.Save();
    }

    /// <summary>Raised when a manual check finds a new version (the view then shows the update dialog).</summary>
    public event EventHandler? UpdateFound;

    [RelayCommand]
    private async Task CheckUpdateAsync()
    {
        if (await Updates.CheckAsync(manual: true))
        {
            UpdateFound?.Invoke(this, EventArgs.Empty);
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private ProviderEditItem? _selected;

    public bool HasSelection => Selected is not null;

    [ObservableProperty]
    private string? _testMessage;

    [ObservableProperty]
    private bool _testFailed;

    [ObservableProperty]
    private bool _isTesting;

    partial void OnSelectedChanged(ProviderEditItem? oldValue, ProviderEditItem? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }
        if (newValue is not null)
        {
            newValue.IsSelected = true;
        }
        TestMessage = null;
    }

    [RelayCommand]
    private void Select(ProviderEditItem? item) => Selected = item;

    [RelayCommand]
    private void Add()
    {
        var item = new ProviderEditItem(new Provider { Name = Items.Count == 0 ? "默认" : $"配置 {Items.Count + 1}" });
        if (Items.Count == 0)
        {
            item.IsActive = true;
        }
        Items.Add(item);
        Selected = item;
    }

    [RelayCommand]
    private void Remove()
    {
        if (Selected is not { } item)
        {
            return;
        }
        var index = Items.IndexOf(item);
        Items.Remove(item);
        if (item.IsActive && Items.Count > 0)
        {
            Items[0].IsActive = true;
        }
        Selected = Items.Count == 0 ? null : Items[Math.Clamp(index, 0, Items.Count - 1)];
    }

    [RelayCommand]
    private void MakeActive()
    {
        if (Selected is null)
        {
            return;
        }
        foreach (var i in Items)
        {
            i.IsActive = i == Selected;
        }
    }

    [RelayCommand]
    private async Task TestAsync()
    {
        if (Selected is not { } item)
        {
            return;
        }
        var p = item.ToProvider();
        if (!p.IsComplete)
        {
            TestFailed = true;
            TestMessage = "请填写 Endpoint、Model 和 API Key。";
            return;
        }
        IsTesting = true;
        TestFailed = false;
        TestMessage = "正在连接…";
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var chars = 0;
            await foreach (var e in _client.StreamAsync(new ChatEndpoint(p.Endpoint, p.Model, p.ApiKey),
                               Prompts.SystemPrompt(TranslationMode.EnTerm), "hello", cts.Token))
            {
                if (e.Kind == StreamEventKind.Content)
                {
                    chars += e.Text!.Length;
                }
                if (e.Kind != StreamEventKind.Usage)
                {
                    TestMessage = $"已连接，首字 {e.ElapsedMs / 1000:0.00}s，接收中…";
                }
            }
            TestFailed = false;
            TestMessage = $"连接成功，收到 {chars} 个字符。";
        }
        catch (OperationCanceledException)
        {
            TestFailed = true;
            TestMessage = "连接超时。";
        }
        catch (Exception e)
        {
            TestFailed = true;
            TestMessage = e.Message;
        }
        finally
        {
            IsTesting = false;
        }
    }

    /// <summary>Validates and writes the providers. Returns an error message, or null when saved.</summary>
    public string? Save()
    {
        foreach (var i in Items)
        {
            if (!i.ToProvider().IsComplete)
            {
                Selected = i;
                return $"「{i.Title}」缺少 Endpoint、Model 或 API Key。";
            }
            if (!Uri.TryCreate(EndpointNormalizer.Normalize(i.Endpoint), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                Selected = i;
                return $"「{i.Title}」的 Endpoint 不是有效的 http(s) 地址。";
            }
        }
        var providers = Items.Select(i =>
        {
            var p = i.ToProvider();
            p.Endpoint = EndpointNormalizer.Normalize(p.Endpoint);
            return p;
        }).ToList();
        _store.Replace(providers, Items.FirstOrDefault(i => i.IsActive)?.Id);
        return null;
    }

    // ---- Appearance ---------------------------------------------------------------------------------------------

    [ObservableProperty]
    private string? _appearance;

    [ObservableProperty]
    private string? _accent;

    partial void OnAppearanceChanged(string? value)
    {
        if (_syncingTheme || !ThemeChoices.TryParseAppearance(value, out var appearance) || appearance == ArcTheme.State.Appearance)
        {
            return;
        }
        ArcTheme.Apply(t => t.Appearance(appearance));
    }

    partial void OnAccentChanged(string? value)
    {
        if (_syncingTheme || !ThemeChoices.TryParseAccent(value, out var accent))
        {
            return;
        }
        ArcTheme.Apply(t => t.Accent(accent));
    }

    private void ShowTheme(ArcThemeState state)
    {
        _syncingTheme = true;
        Appearance = state.Appearance.ToString();
        Accent = ThemeChoices.AccentName(state.Accent);
        _syncingTheme = false;
    }
}
